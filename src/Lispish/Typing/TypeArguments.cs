using System.Runtime.CompilerServices;

namespace Lispish;

// What is known of a generic union and its type arguments, which Admit asks as it walks a value.
internal static class TypeArguments
{
    // The fields that depend on the arguments, for each case, by the arguments themselves.
    private static readonly ConditionalWeakTable<IReadOnlyList<TypeExpr>,
        System.Collections.Concurrent.ConcurrentDictionary<RecordType, (int Index, TypeExpr Type)[]>> Plans = [];

    // The unions whose fields are being asked about, which a union that holds itself in a collection comes back to.
    [ThreadStatic] private static HashSet<TypeDef>? _asking;

    // Whether the value's case can be of the instance, where it says which it makes.
    internal static bool CaseFits(RecordValue value, IReadOnlyList<TypeExpr> arguments) =>
        value.Type.Sum is not { } sum || sum.Case(value.Type.Name) is not { } made || SumTypes.CanBe(sum, made, arguments);

    /// <summary>The union that a field's type, as its declaration writes it, is of, or null.</summary>
    public static TypeDefUse? SumOf(TypeExpr type) =>
        type is NamedType { Declared: { Definition.Kind: TypeDefKind.Sum } use } ? use : null;

    // The union that a type applies to arguments, and what to, however the type came to be.
    public static (TypeDef? Definition, IReadOnlyList<TypeExpr> Arguments) Applied(TypeExpr type) =>
        type is DeclaredType { IsOnlyWritten: false } declared ? (declared.Declared?.Definition, declared.Arguments)
        : SumOf(type) is { } use ? (use.Definition, use.Arguments)
        : (null, []);

    public static bool IsOf(SExprBase value, TypeDefUse use) =>
        value is RecordValue { Type.Sum: { } sum } record && sum.Equals(use.Definition)
        && (use.CaseName is null || record.Type.Name == use.CaseName)
        && (use.Arguments.Count == 0 || CaseFits(record, use.Arguments));

    // As the fields of a generic union are when a value of it is made, which leaves nothing to walk down for.
    internal static bool AllowAnything(IReadOnlyList<TypeExpr> arguments) => arguments.All(a => a.Equals(TypeExpr.Any));

    // The one choice that the value can be of, where that can be told without looking into it; else all of them.
    internal static TypeExpr OnlyChoice(SExprBase value, UnionType union)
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

    internal static bool HoldsSum(TypeExpr type) => SumOf(type) is not null || type switch
    {
        NamedType named => named.Arguments.Any(HoldsSum),
        UnionType union => union.Choices.Any(HoldsSum),
        TupleType tuple => tuple.Items.Any(HoldsSum),
        IntersectionType all => all.All.Any(HoldsSum),
        ShapeType shape => shape.Entries.Any(e => HoldsSum(e.Type)),
        BoundedType bounded => HoldsSum(bounded.Type),
        WhereType where => HoldsSum(where.Type),
        DeclaredType { IsOnlyWritten: false } declared => declared.Arguments.Count > 0,
        _ => false
    };

    internal static bool Covers(IReadOnlyList<TypeExpr> marked, IReadOnlyList<TypeExpr> asked) =>
        ReferenceEquals(marked, asked)
        || marked.Count == asked.Count && CoversEach(marked, asked);

    private static bool CoversEach(IReadOnlyList<TypeExpr> marked, IReadOnlyList<TypeExpr> asked)
    {
        for (var i = 0; i < marked.Count; i++)
            if (!Remembered.Covers(marked[i], asked[i]))
                return false;
        return true;
    }

    internal static (int Index, TypeExpr Type)[] Plan(RecordType record, IReadOnlyList<TypeExpr> arguments) =>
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
