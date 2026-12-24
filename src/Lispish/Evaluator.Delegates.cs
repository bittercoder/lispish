namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>The evaluator running on this thread, which a delegate made now will call back into.</summary>
    [ThreadStatic] internal static Evaluator? Current;

    /// <summary>
    /// What is told of an error in a function that .NET called on a thread of its own, such as a timer's, through a
    /// delegate that returns nothing. Nothing there can catch it, and .NET would end the process. Unless this is set the
    /// error is thrown to the caller, which suits a program that hosts the evaluator and calls its own delegates.
    /// </summary>
    public Action<Exception>? UnhandledCallbackError { get; set; }

    internal void ReportCallbackErrorsTo(TextWriter writer, bool color) => UnhandledCallbackError ??= error =>
        writer.WriteLine($"Unhandled error in a function that .NET called:\n{DiagnosticRenderer.Render(error, color)}");

    /// <summary>Calls a function for .NET, which may be doing so from any thread, or long after it was given it.</summary>
    internal SExprBase CallFromDotNet(
        SExprBase function, SExprBase[] args, SourcePosition at = default, List? call = null)
    {
        ThrowIfDisposed();
        var outer = Current;
        Current = this;
        EnterCall(at);
        try
        {
            return Invoke(function, args, at, call);
        }
        finally
        {
            _depth--;
            Current = outer;
        }
    }
}
