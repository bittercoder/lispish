namespace Lispish;

/// <summary>
/// (dosync body...) runs the body as one transaction: what it does to trefs happens all at once, or not at all, and it
/// is run again if another transaction changed what it read.
/// </summary>
internal sealed class DosyncForm() : KernelForm("dosync")
{
    protected override Evaluator.SpecialForm Describe() => new("(dosync body...)", "Runs the body as one transaction, which changes trefs all at once or not at all, and runs it again if another changed what it read.")
    {
        Check = static (_, form) => Check(form),
        Example = "(let [hits (tref 0)] (dosync (swap! hits inc)))",
        Parts = [FormPart.Code("body...")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(evaluator.Transact(() =>
        {
            var body = context.Child();
            Reach(body).Item2.EndsRecur = true;
            return body.EvalBody(form.Rest);
        }, form.Position));
    }

    private static void Check(List form)
    {
        if (form.Count < 2) throw Evaluator.Misshapen("dosync expects (dosync body...)", form);
    }
}
