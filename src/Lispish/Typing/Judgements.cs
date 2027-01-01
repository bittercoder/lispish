namespace Lispish;

// One type judged against the type taken where it is written, and not found to fit entirely.
internal sealed record Judgement(SExprBase Site, TypeExpr Given, TypeExpr Wanted, Verdict Verdict);

// What one check has judged, and which of it the check's policy reports.
internal sealed class Judgements(Policy policy, Action<Judgement>? record = null)
{
    public Policy Policy => policy;

    public bool Reports(SExprBase site, TypeExpr given, TypeExpr wanted)
    {
        if (!Relations.Judges(given)) return false;
        var verdict = Relations.Relate(given, wanted);
        if (verdict.Answer != Answer.Yes) record?.Invoke(new(site, given, wanted, verdict));
        return policy.Reports(verdict);
    }
}
