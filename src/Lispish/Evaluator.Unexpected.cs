namespace Lispish;

// The last resort: whatever .NET throws that was not turned into a Lispish error where it happened becomes one here, so
// that nothing else reaches a program, the REPL or a script.
public sealed partial class Evaluator
{
    // Whether what was thrown is neither an error of Lispish's own nor one of the signals it works by.
    internal static bool IsUnexpected(Exception e) =>
        e is not (EvalException or ParseException or ControlTransfer or OperationCanceledException
            or OutOfMemoryException)
        && !ProcessSystem.CannotBeCaught(e);

    // What only a mistake in Lispish itself raises, when no .NET method of the program's was being called.
    private static bool IsFault(Exception e) =>
        e is InvalidCastException or NullReferenceException or IndexOutOfRangeException or KeyNotFoundException
            or ArrayTypeMismatchException;

    /// <summary>
    /// A Lispish error for an exception that nothing expected. It keeps the exception as its cause, so a program can
    /// still catch it by type.
    /// </summary>
    internal static EvalException Unexpected(Exception e, string? name, SourcePosition at)
    {
        if (!IsFault(e))
        {
            var said = e.Message.ReplaceLineEndings(" ");
            var by = name ?? "this code";
            return new EvalException(name is null ? said : $"{name}: {said}", at, e)
            {
                Explain = _ => new Diagnostic("Could not be done")
                {
                    Primary = new Label(default, $"{by} could not do this"),
                    Text = said,
                    Hint = $"Check the arguments given to {by}, or wrap the call in try to handle the failure."
                }
            };
        }

        var detail = $"{name ?? "this code"} could not use what it was given";
        return new EvalException(detail, at, e)
        {
            Explain = _ => new Diagnostic("Internal error")
            {
                Primary = new Label(default, detail),
                Hint = $"This is a fault in Lispish ({e.GetType().Name}), not only in your code. "
                       + "Check the arguments of this call, and report it with the code that caused it."
            }
        };
    }
}
