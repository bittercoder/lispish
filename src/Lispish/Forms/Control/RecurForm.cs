namespace Lispish;

/// <summary>
/// (recur argument...) calls the function it is written in again. What it evaluates to is that call, in place of the form,
///
/// so that in tail position it takes no stack. In an async function it also waits for the call, as await does.
/// </summary>
internal sealed class RecurForm() : WaitingForm("recur")
{
    protected override Evaluator.SpecialForm Describe() => new("(recur argument...)",
        "Calls the function or loop that it is in again with these arguments. In tail position it takes no stack.")
    {
        Parts = [FormPart.Code("[argument...]")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (_, env) = Reach(context);
        var call = BindingList.Build([Evaluator.RecurTarget(env, form), .. form.Rest], form.Position);
        return new Step(call, env);
    }

    public override bool PlacesErrors(List form) => true;

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        if (UsesUpTurn(tail, ref progress)) return Wait.Yield();

        return GoRound(evaluator, form, tail, env);
    }

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        if (progress.State is not Yielded yielded) return Wait.Await(value);

        yielded.Turn.CheckDoom();
        progress.State = null;
        return GoRound(evaluator, form, yielded.Tail, env);
    }

    // In tail position the function's body is carried on with, so no task is made for the call.
    internal static Wait GoRound(Evaluator evaluator, List form, bool tail, Environment env)
    {
        var target = evaluator.AsyncFunction(Evaluator.RecurTarget(env, form));
        return tail
            ? Wait.AwaitCall(target, form, env)
            : Wait.For(BindingList.Build([target, .. form.Rest], form.Position), env);
    }
}
