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

    // The unions whose fields are being asked about, which a union that holds itself in a collection comes back to.
    [ThreadStatic] private static HashSet<TypeDef>? _asking;

    private sealed record Trail(Trail? Before, PathStep Step);

    public static bool Accepts(RecordValue value, IReadOnlyList<TypeExpr> arguments, Func<SExprBase, SExprBase, bool>? passes) =>
        AllowAnything(arguments)
        || value.CheckedFor is { } marked && Covers(marked, arguments)
        || CaseFits(value, arguments) && Walk(value, arguments, passes, found: null);

    // Whether the value's case can be of the instance, where it says which it makes.
    private static bool CaseFits(RecordValue value, IReadOnlyList<TypeExpr> arguments) =>
        value.Type.Sum is not { } sum || sum.Case(value.Type.Name) is not { } made || SumTypes.CanBe(sum, made, arguments);

    // Each thing held that does not fit, and the way to it.
    public static IReadOnlyList<Mismatch> Find(RecordValue value, IReadOnlyList<TypeExpr> arguments,
        Func<SExprBase, SExprBase, bool>? passes)
    {
        var found = new System.Collections.Generic.List<Mismatch>();
        // A case that is of another instance is wrong as it stands, not for what it holds.
        if (CaseFits(value, arguments)) Walk(value, arguments, passes, found);
        return found;
    }

    /// <summary>The union that a field's type, as its declaration writes it, is of, or null.</summary>
    public static TypeDefUse? SumOf(TypeExpr type) =>
        type is NamedType { Declared: { Definition.Kind: TypeDefKind.Sum } use } ? use : null;

    // The union that a type applies to arguments, and what to, however the type came to be.
    public static (TypeDef? Definition, IReadOnlyList<TypeExpr> Arguments) Applied(TypeExpr type) =>
        type is DeclaredType declared ? (declared.Declared?.Definition, declared.Arguments)
        : SumOf(type) is { } use ? (use.Definition, use.Arguments)
        : (null, []);

    public static bool IsOf(SExprBase value, TypeDefUse use) =>
        value is RecordValue { Type.Sum: { } sum } record && sum.Equals(use.Definition)
        && (use.CaseName is null || record.Type.Name == use.CaseName)
        && (use.Arguments.Count == 0 || CaseFits(record, use.Arguments));

    // As the fields of a generic union are when a value of it is made, which leaves nothing to walk down for.
    private static bool AllowAnything(IReadOnlyList<TypeExpr> arguments) => arguments.All(a => a.Equals(TypeExpr.Any));

    // Whether all that the value holds fits. Without somewhere to put what does not, it stops at the first.
    private static bool Walk(RecordValue root, IReadOnlyList<TypeExpr> arguments,
        Func<SExprBase, SExprBase, bool>? passes, System.Collections.Generic.List<Mismatch>? found)
    {
        var pending = new Stack<(SExprBase Value, TypeExpr? Type, IReadOnlyList<TypeExpr> Arguments, Trail? Trail)>();
        var seen = new Dictionary<RecordValue, IReadOnlyList<TypeExpr>>(ReferenceEqualityComparer.Instance);
        // False once something is met whose answer can change, after which nothing is marked.
        var lasting = true;
        var fits = true;
        pending.Push((root, null, arguments, null));
        while (pending.TryPop(out var next))
        {
            var (value, type, applied, trail) = next;
            if (type is not null)
            {
                if (type is UnionType union)
                {
                    if (value is NilValue && union.Choices.Contains(TypeExpr.Nil)) continue;
                    type = OnlyChoice(value, union);
                }

                if (SumOf(type) is { } use && IsOf(value, use))
                {
                    if (AllowAnything(use.Arguments)) continue;
                    applied = use.Arguments;
                }
                else
                {
                    if (PushItems(value, type, applied, trail)) continue;
                    if (!TypeRules.Accepts(value, type, passes))
                    {
                        if (found is null) return false;
                        fits = false;
                        found.Add(Refused(value, type, trail));
                    }

                    lasting = lasting && Remembered.Keeps(type, passes);
                    continue;
                }
            }

            var node = (RecordValue)value;
            if (node.CheckedFor is { } marked && Covers(marked, applied)) continue;
            if (seen.TryGetValue(node, out var already) && Covers(already, applied)) continue;
            seen[node] = applied;
            _nodesChecked++;
            var plan = Plan(node.Type, applied);
            // Pushed last to first, so that the first field that is wrong is the one reported.
            for (var i = plan.Length - 1; i >= 0; i--)
            {
                var (index, field) = plan[i];
                pending.Push((node.Values[index], field, applied,
                    Step(trail, new(index) { Field = node.Type.Fields[index] })));
            }
        }

        if (fits && lasting)
            foreach (var (node, applied) in seen)
                node.CheckedFor = applied;
        return fits;

        Trail? Step(Trail? before, PathStep step) => found is null ? null : new(before, step);

        // Items are walked here too, so that a value that holds others of its type in a collection needs no stack either.
        bool PushItems(SExprBase value, TypeExpr type, IReadOnlyList<TypeExpr> applied, Trail? trail)
        {
            if (!HoldsSum(type)) return false;
            var held = new System.Collections.Generic.List<(SExprBase, TypeExpr, PathStep)>();
            switch (value, type)
            {
                case (List list, NamedType { Name: "List" or "Seq", Arguments: [var of] }):
                    held.AddRange(list.Select((each, i) => (each, of, new PathStep(i))));
                    break;
                case (VectorValue vector, NamedType { Name: "Vector" or "Seq", Arguments: [var of] }):
                    held.AddRange(vector.Items.Select((each, i) => (each, of, new PathStep(i))));
                    break;
                case (SetValue set, NamedType { Name: "Set", Arguments: [var of] }):
                    held.AddRange(set.Items.Select(each => (each, of, new PathStep(-1))));
                    break;
                case (MapValue map, NamedType { Name: "Map", Arguments: [var key, var of] }):
                    foreach (var entry in map.Items)
                    {
                        held.Add((entry.Key, key, new(0, entry.Key, IsKey: true)));
                        held.Add((entry.Value, of, new(0, entry.Key)));
                    }

                    break;
                case (VectorValue vector, TupleType tuple) when vector.Items.Length == tuple.Items.Count:
                    held.AddRange(vector.Items.Select((each, i) => (each, tuple.Items[i], new PathStep(i))));
                    break;
                default:
                    return false;
            }

            for (var i = held.Count - 1; i >= 0; i--)
            {
                var (each, of, step) = held[i];
                pending.Push((each, of, applied, Step(trail, step)));
            }

            return true;
        }
    }

    // The one choice that the value can be of, where that can be told without looking into it; else all of them.
    private static TypeExpr OnlyChoice(SExprBase value, UnionType union)
    {
        TypeExpr? only = null;
        var candidates = 0;
        var allSums = true;
        foreach (var choice in union.Choices)
        {
            if (choice is NamedType { Name: "nil" }) continue;
            var use = SumOf(choice);
            allSums &= use is not null;
            if (use is not null && !IsOf(value, use)) continue;
            only = choice;
            candidates++;
        }

        // (or T nil) has one choice for any other value, whatever T is.
        var optional = union.Choices is [NamedType { Name: "nil" }, _] or [_, NamedType { Name: "nil" }];
        return candidates == 1 && (allSums || optional) ? only! : union;
    }

    private static bool HoldsSum(TypeExpr type) => SumOf(type) is not null || type switch
    {
        NamedType named => named.Arguments.Any(HoldsSum),
        UnionType union => union.Choices.Any(HoldsSum),
        TupleType tuple => tuple.Items.Any(HoldsSum),
        _ => false
    };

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
            var made = sum.Case(record.Name)!;
            var fields = made.Fields;
            var bound = SumTypes.Solve(sum, made, arguments) ?? [];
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
    public static bool Keeps(TypeDef sum, IReadOnlyList<TypeExpr> arguments, Func<SExprBase, SExprBase, bool>? passes)
    {
        if (!arguments.All(a => Remembered.Keeps(a, passes))) return false;
        var asking = _asking ??= [];
        if (!asking.Add(sum)) return true;
        try
        {
            return sum.Cases.SelectMany(c => c.Fields).Where(f => Depends(f.Type)).All(f => Remembered.Keeps(f.Type, passes));
        }
        finally
        {
            asking.Remove(sum);
        }
    }
}
