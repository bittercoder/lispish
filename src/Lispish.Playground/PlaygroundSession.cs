namespace Lispish.Playground;

/// <summary>
/// Runs source text and reports what a terminal would show. Nothing here waits on a task, so it can be used where
/// there is only one thread, as in a browser.
/// </summary>
public sealed class PlaygroundSession
{
    private readonly Action<PlaygroundOutput> _output;
    private readonly Evaluator _evaluator;
    private readonly ReplPager _pager;

    /// <param name="output">
    /// Told of each thing to show, in order. It may be told of more after a run has ended, by code that was not awaited.
    /// </param>
    public PlaygroundSession(Action<PlaygroundOutput> output)
    {
        _output = output;
        _evaluator = new Evaluator
        {
            UnhandledAsyncError = error => Emit(OutputKind.Error, $"Unhandled error in an async function: {error.Message}")
        };
        _pager = new ReplPager(new LineWriter(line => Emit(OutputKind.Value, line)), color: false);
    }

    /// <summary>Runs an example on its own.</summary>
    public static Task RunOnceAsync(string source, Action<PlaygroundOutput> output) =>
        new PlaygroundSession(output).RunAsync(source);

    /// <summary>Evaluates each expression in the text in turn, stopping at the first that fails.</summary>
    public async Task RunAsync(string source)
    {
        ConsoleRouter.SendTo(text => Emit(OutputKind.Printed, text));

        IReadOnlyList<SExprBase> expressions;
        try
        {
            expressions = Parser.ParseAll(source);
        }
        catch (ParseException e)
        {
            Emit(OutputKind.Error, $"Parse error: {e.Message}");
            return;
        }

        foreach (var expression in expressions)
        {
            try
            {
                await RunOne(expression);
            }
            catch (Exception e) // whatever goes wrong, the page is told rather than the host failing
            {
                Emit(OutputKind.Error, $"Error: {e.Message}");
                return;
            }
        }
    }

    private async Task RunOne(SExprBase expression)
    {
        var value = await _evaluator.EvalAsync(expression);
        _pager.Show(value);
    }

    private void Emit(OutputKind kind, string text) => _output(new PlaygroundOutput(kind, text));

    // The pager writes a line at a time, each of which is something to show.
    private sealed class LineWriter(Action<string> write) : TextWriter
    {
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void WriteLine(string? value) => write(value ?? "");
    }
}
