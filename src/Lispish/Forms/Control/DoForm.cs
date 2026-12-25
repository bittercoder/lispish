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
        Bodies.Start(form.Rest, env, ref progress);

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress) =>
        Bodies.Next(env, ref progress);
}
