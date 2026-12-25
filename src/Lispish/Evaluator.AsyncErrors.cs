namespace Lispish;

// What is shown for an await of something that is not a task, and for an await where there can be none.
public sealed partial class Evaluator
{
    private static EvalException NotATask(SExprBase value, List form)
    {
        var operand = form[1];
        return new EvalException($"await expects a Task or ValueTask, got {value.ToSyntax()}", form.Position)
        {
            Explain = _ =>
            {
                var at = operand.Position.IsKnown ? operand.Position : form.Position;
                var described = Blame.Describe(value);
                var (hint, fix) = value switch
                {
                    ChanValue => ("await waits for a task. A channel is taken from with <!.",
                        Rewritten(form, new List([new Symbol("<!"), operand]), "Take from the channel with <!")),
                    NilValue when operand is List { First: Symbol { Name: "delay-async" } } =>
                        ("delay-async already waits, so leave out the await around it.",
                            Rewritten(form, operand, "Remove await")),
                    // What was written is the value itself, so there is nothing to wait for.
                    _ when operand.ToSyntax() == value.ToSyntax() =>
                        ("It is a value already, so use it without await.", Rewritten(form, operand, "Remove await")),
                    _ => ("await is for what gives a task, such as a call of an async function. Use this value without it.",
                        null)
                };
                return new Diagnostic("Nothing to await")
                {
                    Primary = new Label(at, $"this is {described}, not a task"),
                    Hint = hint,
                    Fixes = fix is null ? [] : [fix]
                };
            }
        };

        static Fix? Rewritten(List form, SExprBase corrected, string title) =>
            FixEdits.Rewrite(form.Position, form, corrected, title, Confidence.Likely);
    }

    // Says it of what was written: await, or <! or >!, which are macros that await.
    internal static EvalException AwaitOutsideAsync(List form)
    {
        return new EvalException(
            "await can only be used in the body of define-async or async-lambda, not in a function or lazy-seq written inside it",
            form.Position)
        {
            // The caret is on what the program wrote, so it is not said which macro wrote the await.
            InExpansion = true,
            Details = new Diagnostic("Not in an async function")
            {
            Primary = new Label(default, "this waits, and the function around it cannot"),
            Text = "await, <!, >! and what uses them work in the body of define-async or async-lambda, and not in a function "
                   + "or lazy-seq written inside one.",
            Hint = "Define the function that waits with define-async, as in (define-async (f) ...), and await its result."
            }
        };
    }
}
