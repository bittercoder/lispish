namespace Lispish;

/// <summary>
/// (dosync body...) runs the body as one transaction: what it does to trefs happens all at once, or not at all, and it
/// is run again if another transaction changed what it read. (dosync :isolation :snapshot body...) checks only what
/// it changes.
/// </summary>
internal sealed class DosyncForm() : KernelForm("dosync")
{
    protected override Evaluator.SpecialForm Describe() => new("(dosync [:isolation level] body...)", "Runs the body as one transaction, which changes trefs all at once or not at all, and runs it again if another changed what it read. The body has a scope of its own, as let's does. Start with :isolation :snapshot to check only what it changes, which lets write skew through.")
    {
        Check = static (_, form) => Check(form),
        Example = "(dosync (reset! (tref 0) 1))",
        Parts = [FormPart.Code("body...")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        var (isolation, parts) = Evaluator.IsolationOption("dosync", form.Rest, form.Position);
        return Step.Value(evaluator.Transact(() =>
        {
            var body = context.Child();
            Reach(body).Item2.EndsRecur = true;
            return body.EvalBody(parts);
        }, isolation, form.Position));
    }

    private static void Check(List form)
    {
        if (form.Count < 2) throw Evaluator.Misshapen("dosync expects (dosync body...)", form);
        Evaluator.IsolationOption("dosync", form.Rest, form.Position);
    }
}
