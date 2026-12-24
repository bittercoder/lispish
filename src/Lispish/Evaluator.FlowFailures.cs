namespace Lispish;

// A flow runs on its own, so one that fails while nothing waits for it or looks at it would say nothing at all. It is
// reported then: after a little while, in which a program that is about to wait for it can, or when the program ends.
public sealed partial class Evaluator
{
    private static readonly TimeSpan TimeToLook = TimeSpan.FromSeconds(1);

    /// <summary>
    /// What is told of a flow that failed and that nothing has waited for or looked at. It is written to standard error
    /// unless this is set.
    /// </summary>
    public Action<string> UnseenFlowFailed { get; set; } = Console.Error.WriteLine;

    // Told of the error itself and the names of the flow and node, instead of the above, where errors are written as data.
    internal Action<Exception, string, string>? UnseenFlowError { get; set; }

    private readonly System.Collections.Generic.List<UnseenFailure> _unseen = [];

    private sealed class UnseenFailure(AtomCell seen, Action tell)
    {
        public AtomCell Seen { get; } = seen;
        public Action Tell { get; } = tell;
        public Timer? Timer { get; set; }
    }

    /// <summary>Reports now, for a program that is ending, what would have been reported shortly.</summary>
    public void ReportUnseenFailures()
    {
        UnseenFailure[] waiting;
        lock (_unseen) waiting = [.. _unseen];
        foreach (var failure in waiting) Report(failure);
    }

    private void Report(UnseenFailure failure)
    {
        lock (_unseen)
            if (!_unseen.Remove(failure)) return;
        failure.Timer?.Dispose();
        if (_disposed || IsTruthy(failure.Seen.Value)) return;
        try
        {
            failure.Tell();
        }
        catch (Exception)
        {
            // This may be on a timer's thread, where an error would end the process.
        }
    }

    private void DropUnseenFailures()
    {
        lock (_unseen)
        {
            foreach (var failure in _unseen) failure.Timer?.Dispose();
            _unseen.Clear();
        }
    }

    private void DefineFlowFailures() =>
        // (%flow-failed! seen flow node item error location)
        DefineBuiltin("%flow-failed!", args =>
        {
            if (args is not [AtomCell seen, var flow, var node, var item, DotNetObject { Value: Exception error }, var at])
                return NilValue.Instance;
            var failure = new UnseenFailure(seen, () =>
            {
                if (UnseenFlowError is { } data) data(error, Name(flow), Name(node));
                else UnseenFlowFailed(Said(flow, node, item, error, at as StringValue));
            });
            lock (_unseen)
            {
                _unseen.Add(failure);
                failure.Timer = new Timer(_ => Report(failure), null, TimeToLook, Timeout.InfiniteTimeSpan);
            }

            return NilValue.Instance;
        });

    private static string Name(SExprBase x) => x is StringValue text ? text.Value : x.ToSyntax();

    private static string Said(SExprBase flow, SExprBase node, SExprBase item, Exception error, StringValue? at)
    {
        var of = item is NilValue ? "" : $", with the item {Blame.Shown(item)},";
        // An error of Lispish's own says where it was; one that .NET threw is shown with where the node is written.
        var why = error is EvalException
            ? DiagnosticRenderer.Render(error)
            : DiagnosticRenderer.Render(new Diagnostic(error.Message.ReplaceLineEndings(" "))
            {
                Hint = at is null ? null : $"The node is at {at.Value}."
            });
        return $"Flow {Name(flow)} failed at node {Name(node)}{of} and nothing was waiting for it:\n{why}\n\n"
               + "To handle it, wait for the flow with flow/result, or give the node :on-error.";
    }
}
