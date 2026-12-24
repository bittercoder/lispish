namespace Lispish.Tests;

// A flow that fails with nothing waiting for it says so. Runs alone, as kept source is shared.
[TestClass(DisableParallelization = true)]
public sealed class FlowFailureReportTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    private readonly StringWriter _errors = new();

    public void Dispose() => _folder.Dispose();

    private const string Start = """
        (define f (flow/start (flow adder
          (numbers (flow/source (list 1)))
          (add (flow/map (lambda (x) (+ x "a"))) :in numbers)
          (show (flow/sink (lambda (x) x)) :in add))))

        """;

    private string Run(string source)
    {
        using var own = new Evaluator();
        Assert.Equal(0, Script.Run(_folder.Write("a.lsp", source), [], TextWriter.Synchronized(_errors), own));
        return _errors.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void A_script_that_ends_without_looking_is_told_where_the_flow_failed()
    {
        var said = Run(Start + "(await (System.Threading.Tasks.Task:Delay 100))");
        Assert.StartsWith("Flow adder failed at node add, with the item 1, and nothing was waiting for it:\nerror: ", said);
        Assert.Contains("a.lsp:3:", said);
        Assert.Contains("(add (flow/map (lambda (x) (+ x \"a\"))) :in numbers)", said);
        Assert.EndsWith("To handle it, wait for the flow with flow/result, or give the node :on-error.\n", said);
        Assert.Equal(2, said.Split("nothing was waiting").Length);
    }

    [Fact]
    public async Task A_long_running_program_is_told_without_ending()
    {
        using var own = new Evaluator();
        var told = new TaskCompletionSource<string>();
        own.UnseenFlowFailed = said => told.TrySetResult(said);
        own.EvalAll(Start);
        await told.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("(await (flow/wait f))")]
    [InlineData("(try (await (flow/result f)) (catch System.Exception e nil))")]
    [InlineData("(await (System.Threading.Tasks.Task:Delay 100))\n(flow/error f)")]
    [InlineData("(await (System.Threading.Tasks.Task:Delay 100))\n(flow/status f)")]
    public void A_program_that_looks_at_the_flow_is_not_told_twice(string look) =>
        Assert.Equal("", Run(Start + look));
}
