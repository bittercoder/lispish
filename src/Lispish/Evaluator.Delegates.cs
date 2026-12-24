namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>The evaluator running on this thread, which a delegate made now will call back into.</summary>
    [ThreadStatic] internal static Evaluator? Current;

    /// <summary>
    /// What is told of an error in a function that .NET called where nothing could catch it, through a delegate that
    /// returns nothing: a thread, a timer or the thread pool, or an event handler that no task is running. .NET would
    /// end the process. Any other caller, such as a task, has the error thrown to it, as every caller does unless this is
    /// set, which suits a program that hosts the evaluator and calls its own delegates.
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
