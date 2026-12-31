namespace Lispish;

public sealed partial class Evaluator
{
    // (%match-coverage clauses) judges the clauses of a match, as %match-clauses gives them, by their patterns alone. It
    // gives nil, ("wrong" message) or ("incomplete" missing patterns).
    private void DefineMatchCoverage() => DefineBuiltin("%match-coverage", args =>
    {
        var clauses = new System.Collections.Generic.List<CoverClause>();
        foreach (var clause in ((List)args[0]).Cast<List>())
        {
            var parts = clause.ToArray();
            var isElse = parts[0] is KeywordValue { Name: "else" };
            clauses.Add(new(isElse ? CoverPattern.Wild.Instance : CoverPatterns.Read(parts[0], HeadOfPattern),
                parts[2] is List { IsEmpty: false }, isElse));
        }

        if (MatchShape.Wrong(clauses) is { } wrong)
            return new List([new StringValue("wrong"), new StringValue(wrong)]);
        var missing = MatchCoverage.Missing(clauses, CoverType.Unknown);
        return missing.Count == 0
            ? NilValue.Instance
            : new List([new StringValue("incomplete"), Strings(missing.Select(m => m.Said)), Strings(missing.Select(m => m.Pattern))]);

        static List Strings(IEnumerable<string> items) => new([.. items.Distinct().Select(i => new StringValue(i))]);
    });

    // (%pattern-types name) is for a type pattern whose head .NET has no type of, but Lispish does, such as Integer or
    // one that deftype made. It gives the .NET types whose values the pattern takes, and nil for any other head.
    private void DefinePatternTypes() => DefineBuiltin("%pattern-types", args =>
    {
        if (args is not [Symbol head] || TypedByLispish(head) is not { } type) return NilValue.Instance;
        return Cons(new Symbol("list"), new List([.. Carriers(type).Select(carrier =>
            (SExprBase)new List([new Symbol("typeof"), new Symbol(carrier.FullName!)]))]));

        static List Cons(SExprBase first, List rest) => List.Cons(first, rest);
    });

    private TypeExpr? TypedByLispish(Symbol head)
    {
        var scope = _expandingIn ?? _global;
        if (DotNet.TryFindType(ExpandTypeName(head, scope), out _)) return null;
        try
        {
            return TypeNamedBy(head, scope);
        }
        catch (EvalException)
        {
            // A name that is no type is left for typeof to report.
            return null;
        }
    }

    // What a .NET union can hold that is of the type.
    private static IEnumerable<Type> Carriers(TypeExpr type)
    {
        if (type is not NamedType { Name: var name } || !BuiltInType.All.TryGetValue(name, out var built)) return [];
        Type[] whole =
        [
            typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long),
            typeof(ulong), typeof(System.Numerics.BigInteger)
        ];
        return name switch
        {
            "Integer" => whole,
            "Number" => [.. whole, typeof(float), typeof(double), typeof(decimal), typeof(RatioValue)],
            _ => built.Carrier is { } carrier && carrier != typeof(void) ? [carrier] : []
        };
    }

    // match has rewritten what it can, so a head that is no record's is a type's.
    private PatternHead HeadOfPattern(Symbol head)
    {
        if (FindRecord(head) is not { Retired: false } record) return new PatternHead.Named(new NamedType(head.Name));
        var use = record.Use ?? new TypeDefUse(TypeDef.Record(record.Scope?.ModuleName ?? "", record.Name,
            () => [.. record.Fields.Select(f => new TypeField(f, TypeExpr.Any))]), []);
        return new PatternHead.Case(use.Definition, record.Name);
    }
}
