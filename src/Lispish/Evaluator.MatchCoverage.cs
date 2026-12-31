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

    // match has rewritten what it can, so a head that is no record's is a type's.
    private PatternHead HeadOfPattern(Symbol head)
    {
        if (FindRecord(head) is not { Retired: false } record) return new PatternHead.Named(new NamedType(head.Name));
        var use = record.Use ?? new TypeDefUse(TypeDef.Record(record.Scope?.ModuleName ?? "", record.Name,
            () => [.. record.Fields.Select(f => new TypeField(f, TypeExpr.Any))]), []);
        return new PatternHead.Case(use.Definition, record.Name);
    }
}
