using System.Runtime.CompilerServices;

namespace Lispish;

// Whether a value of a generic union holds what its type arguments say, all the way down. Nodes are walked on a stack of
// their own, so a deep value needs none of the thread's, and each is marked with the arguments it was found to fit.
internal static class TypeArguments
{
    [ThreadStatic] private static long _nodesChecked;

    /// <summary>How many records this thread has looked into, for tests to count.</summary>
    internal static long NodesChecked => _nodesChecked;

    // The fields that depend on the arguments, for each case, by the arguments themselves.
    private static readonly ConditionalWeakTable<IReadOnlyList<TypeExpr>,
        System.Collections.Concurrent.ConcurrentDictionary<RecordType, (int Index, TypeExpr Type)[]>> Plans = [];

    private sealed record Trail(Trail? Before, PathStep Step);

    public static bool Accepts(RecordValue value, IReadOnlyList<TypeExpr> arguments, Func<SExprBase, SExprBase, bool>? passes) =>
        AllowAnything(arguments)
        || value.CheckedFor is IReadOnlyList<TypeExpr> marked && Covers(marked, arguments)
        || Walk(value, arguments, passes, traced: false) is null;

    // The first thing held that does not fit, and the way to it, or null.
    public static Mismatch? Find(RecordValue value, IReadOnlyList<TypeExpr> arguments, Func<SExprBase, SExprBase, bool>? passes) =>
        Walk(value, arguments, passes, traced: true);

    /// <summary>Whether what a type leads to is a generic union applied to arguments.</summary>
    public static TypeDefUse? SumOf(TypeExpr type) =>
        type is NamedType { Declared: { Definition.Kind: TypeDefKind.Sum } use } ? use : null;

    public static bool IsOf(SExprBase value, TypeDefUse use) =>
        value is RecordValue { Type.Sum: { } sum } record && sum.Equals(use.Definition)
        && (use.CaseName is null || record.Type.Name == use.CaseName);

    // As the fields of a generic union are when a value of it is made, which leaves nothing to walk down for.
    private static bool AllowAnything(IReadOnlyList<TypeExpr> arguments) => arguments.All(a => a.Equals(TypeExpr.Any));

    private static Mismatch? Walk(RecordValue root, IReadOnlyList<TypeExpr> arguments,
        Func<SExprBase, SExprBase, bool>? passes, bool traced)
    {
        var pending = new Stack<(SExprBase Value, TypeExpr? Type, IReadOnlyList<TypeExpr> Arguments, Trail? Trail)>();
        var seen = new Dictionary<RecordValue, IReadOnlyList<TypeExpr>>(ReferenceEqualityComparer.Instance);
        // False once something is met whose answer can change, after which nothing is marked.
        var lasting = true;
        pending.Push((root, null, arguments, null));
        while (pending.TryPop(out var next))
        {
            var (value, type, applied, trail) = next;
            if (type is not null)
            {
                if (type is UnionType { Choices: var choices })
                {
                    if (value is NilValue && choices.Contains(TypeExpr.Nil)) continue;
                    type = choices.FirstOrDefault(c => SumOf(c) is { } of && IsOf(value, of)) ?? type;
                }

                if (SumOf(type) is { } use)
                {
                    if (!IsOf(value, use)) return Refused(value, type, trail);
                    if (AllowAnything(use.Arguments)) continue;
                    applied = use.Arguments;
                }
                else
                {
                    if (PushItems(value, type, applied, trail)) continue;
                    if (!TypeRules.Accepts(value, type, passes)) return Refused(value, type, trail);
                    lasting = lasting && Remembered.Keeps(type, passes);
                    continue;
                }
            }

            var node = (RecordValue)value;
            if (node.CheckedFor is IReadOnlyList<TypeExpr> marked && Covers(marked, applied)) continue;
            if (seen.TryGetValue(node, out var already) && Covers(already, applied)) continue;
            seen[node] = applied;
            _nodesChecked++;
            var plan = Plan(node.Type, applied);
            // Pushed last to first, so that the first field that is wrong is the one reported.
            for (var i = plan.Length - 1; i >= 0; i--)
            {
                var (index, field) = plan[i];
                pending.Push((node.Values[index], field, applied,
                    traced ? new(trail, new(index) { Field = node.Type.Fields[index] }) : null));
            }
        }

        if (lasting)
            foreach (var (node, applied) in seen)
                node.CheckedFor = applied;
        return null;

        // Items are walked here too, so that a value that holds others of its type in a collection needs no stack either.
        bool PushItems(SExprBase value, TypeExpr type, IReadOnlyList<TypeExpr> applied, Trail? trail)
        {
            var (items, item) = (value, type) switch
            {
                (List list, NamedType { Name: "List" or "Seq", Arguments: [var of] }) => ((IEnumerable<SExprBase>?)list, of),
                (VectorValue vector, NamedType { Name: "Vector" or "Seq", Arguments: [var of] }) => (vector.Items, of),
                _ => (null, type)
            };
            if (items is null || SumOf(TypeSubstitution.WithoutNil(item)) is null) return false;
            foreach (var (each, i) in items.Select((each, i) => (each, i)).Reverse())
                pending.Push((each, item, applied, traced ? new(trail, new(i)) : null));
            return true;
        }
    }

    private static Mismatch Refused(SExprBase value, TypeExpr type, Trail? trail)
    {
        var path = new System.Collections.Generic.List<PathStep>();
        for (; trail is not null; trail = trail.Before) path.Add(trail.Step);
        path.Reverse();
        return new(Trouble.Wrong, path, value, type);
    }

    private static bool Covers(IReadOnlyList<TypeExpr> marked, IReadOnlyList<TypeExpr> asked) =>
        ReferenceEquals(marked, asked)
        || marked.Count == asked.Count && marked.Zip(asked).All(p => Remembered.Covers(p.First, p.Second));

    private static (int Index, TypeExpr Type)[] Plan(RecordType record, IReadOnlyList<TypeExpr> arguments) =>
        Plans.GetOrCreateValue(arguments).GetOrAdd(record, static (record, arguments) =>
        {
            var sum = record.Sum!;
            var fields = sum.Case(record.Name)!.Fields;
            var bound = sum.Parameters.Zip(arguments).ToDictionary(p => p.First, p => p.Second, StringComparer.Ordinal);
            return
            [
                .. fields.Select((f, i) => (Index: i, f.Type))
                    .Where(f => Depends(f.Type))
                    .Select(f => (f.Index, Type: Reused(TypeSubstitution.Of(f.Type, v => bound.GetValueOrDefault(v.Name)), arguments)))
                    .Where(f => !f.Type.Equals(TypeExpr.Any))
            ];
        }, arguments);

    // The same arguments as before are the same list, so that going down a value makes one plan rather than one a level.
    private static TypeExpr Reused(TypeExpr type, IReadOnlyList<TypeExpr> arguments) =>
        type is UnionType union ? new UnionType([.. union.Choices.Select(c => Reused(c, arguments))])
        : SumOf(type) is { } use && Covers(use.Arguments, arguments) && Covers(arguments, use.Arguments)
            ? type.Declaring(use with { Arguments = arguments })
            : type;

    // Whether what a field takes varies with the arguments, or applies a union, which making the value need not have checked.
    private static bool Depends(TypeExpr type) =>
        type is TypeVariable
        || type.Declared is { Arguments.Count: > 0 }
        || type switch
        {
            NamedType named => named.Arguments.Any(Depends),
            UnionType union => union.Choices.Any(Depends),
            IntersectionType all => all.All.Any(Depends),
            TupleType tuple => tuple.Items.Any(Depends),
            ShapeType shape => shape.Entries.Any(e => Depends(e.Type)),
            BoundedType bounded => Depends(bounded.Type),
            WhereType where => Depends(where.Type),
            _ => false
        };

    // Whether the answer for a value of a generic union can never change: the arguments and what the fields hold cannot.
    public static bool Keeps(TypeDef sum, IReadOnlyList<TypeExpr> arguments, Func<SExprBase, SExprBase, bool>? passes) =>
        arguments.All(a => Remembered.Keeps(a, passes)) && KeepsFields(sum, passes, []);

    private static bool KeepsFields(TypeDef sum, Func<SExprBase, SExprBase, bool>? passes, HashSet<TypeDef> seen)
    {
        if (!seen.Add(sum)) return true;
        return sum.Cases.SelectMany(c => c.Fields).Where(f => Depends(f.Type)).All(f => Lasts(f.Type));

        bool Lasts(TypeExpr type) =>
            type is TypeVariable
            || (SumOf(TypeSubstitution.WithoutNil(type)) is { } use
                ? use.Arguments.All(Lasts) && KeepsFields(use.Definition, passes, seen)
                : type is NamedType { Name: "List" or "Vector", Arguments: [var item] } ? Lasts(item)
                : Remembered.Keeps(type, passes));
    }
}
