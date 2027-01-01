namespace Lispish;

// A known type judged against the type taken where it is used, and not found to fit entirely. A literal that is written
// out is admitted as a value, and is not one of these.
internal sealed record Judgement(SExprBase Site, TypeExpr Given, TypeExpr Wanted, Verdict Verdict);

// What one check has judged, and which of it the check's policy reports.
internal sealed class Judgements(Policy policy, Action<Judgement>? record = null)
{
    // A site can be asked about more than once.
    private readonly HashSet<(SourcePosition, TypeExpr, TypeExpr)> _recorded = [];

    public Policy Policy => policy;

    public bool Reports(SExprBase site, TypeExpr given, TypeExpr wanted)
    {
        if (!Relations.Judges(given)) return false;
        var verdict = Relations.Relate(given, wanted);
        if (verdict.Answer != Answer.Yes && record is not null && _recorded.Add((site.Position, given, wanted)))
            record(new(site, given, wanted, verdict));
        return policy.Reports(verdict);
    }
}
