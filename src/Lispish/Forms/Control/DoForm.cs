using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (do expr...) evaluates each expression and gives the last.
/// </summary>
internal sealed class DoForm() : WaitingForm("do")
{
    protected override Evaluator.SpecialForm Describe() => new("(do expr...)", "Evaluates each expression in order, and gives the last.")
    {
        WrittenParts = ["expr", "body"],
        Parts = [P.Value("[expr...]") with { IsBody = true }]
    };

    public override Step Evaluate(EvalContext context, List form) => context.TailBody(form.Rest);

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress) =>
        From(form.Rest, env, ref progress);

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress) =>
        From(((List)progress.State!).Rest, env, ref progress);

    private static Wait From(List body, Environment env, ref Progress progress)
    {
        if (body.IsEmpty) return Wait.Tail(NilValue.Instance, env);
        if (body.Rest.IsEmpty) return Wait.Tail(body.First, env);
        progress.State = body;
        return Wait.For(body.First, env);
    }
}
