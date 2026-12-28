namespace Lispish.Playground;

public sealed partial class PlaygroundSession
{
    // Far more than a program that fits on a page takes, so that one which never ends is stopped.
    private const long RecordedRunLimit = 300_000;

    /// <summary>
    /// Runs a program on its own and records each line it reaches, each return and each item that enters a node of a
    /// flow. The watches are expressions that are evaluated at every step. After <paramref name="maxSteps"/> steps the
    /// run carries on unrecorded.
    /// </summary>
    public static async Task<Recording> RecordAsync(string source, IReadOnlyList<string> watches, int maxSteps = 2000)
    {
        var output = new List<PlaygroundOutput>();
        var session = new PlaygroundSession(Limited(output)) { _once = true };
        using var recorder = new Recorder(session._state.Evaluator, source, watches, output, maxSteps);
        var finished = await session.RunAsync(
            source, RecordedRunLimit,
            "Stopped: this ran for too long without finishing. Look for a loop or a recursion that never ends.");
        return recorder.Finish(failed: !finished);
    }

    // A recording is sent to the page whole, so output without end has to be cut off here, as limitOutput in the page
    // does for a run. Errors are kept, so that how the run failed is still said.
    private static Action<PlaygroundOutput> Limited(List<PlaygroundOutput> output)
    {
        var (messages, characters, full) = (5_000, 100_000, false);
        var keeping = new Lock();
        return shown =>
        {
            lock (keeping)
            {
                if (shown.Kind == OutputKind.Error) output.Add(shown);
                if (full || shown.Kind == OutputKind.Error) return;
                if (messages-- > 0 && shown.Text.Length <= characters)
                {
                    characters -= shown.Text.Length;
                    output.Add(shown);
                    return;
                }

                full = true;
                output.Add(new PlaygroundOutput(OutputKind.Truncated, "Output was cut off here, as there was too much of it."));
            }
        };
    }
}
