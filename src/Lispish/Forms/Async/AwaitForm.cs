using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (await task) waits for a task, in an async function. It is where one is suspended, so what it asks for is what the
/// evaluator does: a turn for the other processes, and the body of an async function called in tail position.
/// </summary>
internal sealed class AwaitForm() : WaitingForm("await")
{
    protected override Evaluator.SpecialForm Describe() => new("(await task)", "In an async function, waits for a task and gives its result.")
    {
        CheckStatically = static (_, form) => Check(form),
        Parts = [P.Value("task")]
    };

    public override Step Evaluate(EvalContext context, List form) => throw Evaluator.AwaitOutsideAsync(form);

    public override bool PlacesErrors(List form) => form.Count == 2;

    // Each await is a reduction of a process, and when its turn is used up it gives way.
    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        Check(form);
        if (ProcessSystem.Current is { } turn)
        {
            turn.CheckDoom();
            if (turn.Reduce())
            {
                progress.State = new Yielded(turn, tail);
                return Wait.Yield();
            }

            turn.CheckDoom();
        }

        return Operand(evaluator, form, tail, env, ref progress);
    }

    private static void Check(List form)
    {
        if (form.Count < 2) throw Evaluator.Misshapen("await expects (await task)", form);
    }

    // While it waits for the function of a call in tail position, the state is the call.
    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        switch (progress.State)
        {
            case Yielded yielded:
                yielded.Turn.CheckDoom();
                return Operand(evaluator, form, yielded.Tail, env, ref progress);
            case List call:
                return Wait.AwaitCall(value, call, env);
            default:
                return Wait.Await(value);
        }
    }

    // A call of an async function in tail position needs no task: its body can be run here.
    private static Wait Operand(Evaluator evaluator, List form, bool tail, Environment env, ref Progress progress)
    {
        // (await agent agent...) waits for them all.
        var written = form.Count == 2 ? form[1] : BindingList.Build([new Symbol("%agents-done"), .. form.Rest], form.Position);
        var operand = evaluator.ExpandWholeForAsync(written, env);
        if (operand is List { IsEmpty: false, First: Symbol { Package: null, Name: "recur" } } again)
        {
            var target = evaluator.AsyncFunction(Evaluator.RecurTarget(env, again), rewritten: true);
            if (!tail)
            {
                progress.State = null;
                return Wait.For(BindingList.Build([target, .. again.Rest], again.Position), env);
            }

            progress.State = again;
            return Wait.For(target, env);
        }

        if (tail && operand is List { IsEmpty: false } call && evaluator.Meaning(call.First, env) is null)
        {
            progress.State = call;
            return Wait.For(call.First, env);
        }

        progress.State = null;
        return Wait.For(operand, env);
    }

    private sealed record Yielded(LispishProcess Turn, bool Tail);
}
