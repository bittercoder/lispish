namespace Lispish;

/// <summary>
/// (recur argument...) calls the function it is written in again. What it evaluates to is that call, in place of the form,
/// so that in tail position it takes no stack. In an async function it is written out as (await (recur ...)).
/// </summary>
internal sealed class RecurForm() : KernelForm("recur")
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
}
