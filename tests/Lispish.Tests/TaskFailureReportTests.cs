namespace Lispish.Tests;

// The task of go, ch/each or ch/sink that fails with nothing looking at it says so. Runs alone, as kept source is shared.
[TestClass(DisableParallelization = true)]
public sealed class TaskFailureReportTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    private readonly StringWriter _errors = new();

    public void Dispose() => _folder.Dispose();

    // Only the end of the script reports, unless a test waits for the timer, so that no test depends on how long a
    // second turns out to be.
    private string Run(string source, bool json = false, int exit = 0)
    {
        using var own = new Evaluator { TimeToLook = Timeout.InfiniteTimeSpan };
        Assert.Equal(exit, Script.Run(_folder.Write("a.lsp", source), [], TextWriter.Synchronized(_errors), own, json: json));
        return _errors.ToString().ReplaceLineEndings("\n").Replace("/private" + _folder.Path + "/", "")
            .Replace(_folder.Path + System.IO.Path.DirectorySeparatorChar, "");
    }

    private static int Reports(string said) => said.Split("nothing was waiting").Length - 1;

    [Fact]
    public void A_go_block_that_nothing_looks_at_says_where_it_failed_and_where_it_was_started()
    {
        var said = Run("(go (first 5))");
        Assert.StartsWith("A go block failed and nothing was waiting for it:\nerror: ", said);
        Assert.Contains("a.lsp:1:12", said);
        Assert.Contains("in the go block started here", said);
        Assert.Contains("\nTo handle it, await the task go gives, or catch the error inside the block.\n", said);
        Assert.Equal(1, Reports(said));
    }

    [Theory]
    [InlineData("ch/each", "(ch/each (lambda (x) (first x)) (to-chan (list 5)))")]
    [InlineData("ch/sink", "(ch/sink (lambda (x) (first x)) (to-chan (list 5)))")]
    [InlineData("ch/sink", "(define c (chan 1))\n(close! c (new System.InvalidOperationException \"broken\"))\n(ch/sink (chan 1) c)")]
    [InlineData("ch/each", "(->> (to-chan (list 5)) (ch/each (lambda (x) (first x))))")]
    [InlineData("ch/each", "(apply ch/each (list (lambda (x) (first x)) (to-chan (list 5))))")]
    public void The_task_of_each_or_sink_is_told_of(string what, string program)
    {
        var said = Run(program + "\n(<! (timeout 300))");
        Assert.StartsWith($"A {what} task failed and nothing was waiting for it:\nerror: ", said);
        Assert.Contains($"in the {what} started here", said);
        Assert.Contains("a.lsp:", said);
        Assert.DoesNotContain("ch.lsp", said);
        Assert.Equal(1, Reports(said));
    }

    [Fact]
    public void A_go_block_made_by_a_macro_or_inside_a_function_is_told_of()
    {
        Assert.Equal(1, Reports(Run("(define (start) (go (first 5)))\n(start)\n1")));
        _errors.GetStringBuilder().Clear();
        Assert.Equal(1, Reports(Run("(defmacro later (x) `(go ,x))\n(later (first 5))")));
    }

    [Theory]
    [InlineData("(define t (go (first 5)))\n(try (await t) (catch System.Exception e nil))")]
    [InlineData("(try (await (go (first 5))) (catch System.Exception e nil))")]
    [InlineData("(define t (go (first 5)))\n(.IsFaulted t)")]
    [InlineData("(define t (go (first 5)))\nt.Exception")]
    [InlineData("(define t (go (first 5)))\n(.IsCompleted t)")]
    [InlineData("(try (await (System.Threading.Tasks.Task:WhenAll (list (go (first 5)) (go 1)))) (catch System.Exception e nil))")]
    [InlineData("(try (await (System.Threading.Tasks.Task:WhenAll (vector (go (first 5))))) (catch System.Exception e nil))")]
    [InlineData("(try (await (System.Threading.Tasks.Task:WhenAll (map (lambda (x) (go (first x))) (list 5 6)))) (catch System.Exception e nil))")]
    [InlineData("(define ts (map (lambda (x) (go (first x))) (list 5)))\n(doseq (t ts) (try (await t) (catch System.Exception e nil)))")]
    [InlineData("(define-async (f) (await (go (first 5))))\n(try (await (f)) (catch System.Exception e nil))")]
    [InlineData("(try (await (await (go (go (first 5))))) (catch System.Exception e nil))")]
    [InlineData("(define t (ch/each (lambda (x) (first x)) (to-chan (list 5))))\n(try (await t) (catch System.Exception e nil))")]
    [InlineData("(define-async (f x) (first x))\n(f 5)")]
    [InlineData("(define s (new System.Threading.CancellationTokenSource))\n(.Cancel s)\n(go (.ThrowIfCancellationRequested (.Token s)))")]
    [InlineData("(define s (new System.Threading.CancellationTokenSource))\n(.Cancel s)\n(go (await (System.Threading.Tasks.Task:Delay 10 (.Token s))))\n(<! (timeout 200))")]
    [InlineData("(define p (spawn (async-lambda () (go (exit :done)) (<! (timeout 50)))))\n(<! (timeout 300))")]
    [InlineData("(define out (ch/map (lambda (x) (first x)) (to-chan (list 5))))\n(try (<! out) (catch System.Exception e nil))")]
    [InlineData("(go (try (first 5) (catch System.Exception e nil)))")]
    public void A_program_that_looks_or_has_nothing_to_tell_is_not_told(string program) =>
        Assert.Equal("", Run(program));

    [Fact]
    public void The_task_of_a_block_that_another_gives_as_its_value_is_still_watched() =>
        Assert.Equal(1, Reports(Run("(await (go (go (first 5))))")));

    [Fact]
    public void A_flow_that_fails_in_an_each_stage_is_told_of_once_as_a_flow()
    {
        var said = Run("""
            (define f (flow/start (flow adder
              (numbers (flow/source (list 1)))
              (show (flow/each (lambda (x) (first x))) :in numbers))))
            (<! (timeout 300))
            """);
        Assert.Equal(1, Reports(said));
        Assert.StartsWith("Flow adder failed", said);
    }

    [Fact]
    public void As_json_it_is_one_line_with_the_place_it_was_started()
    {
        var said = Run("(go (first 5))", json: true);
        var line = Assert.Single(said.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        var json = System.Text.Json.JsonDocument.Parse(line).RootElement;
        Assert.Equal("task", json.GetProperty("source").GetString());
        Assert.Equal("go", json.GetProperty("task").GetString());
        Assert.Equal(2, json.GetProperty("labels").GetArrayLength());
        Assert.Contains("await the task", json.GetProperty("hint").GetString());
    }

    [Fact]
    public void The_repl_is_told_when_it_is_left()
    {
        using var own = new Evaluator { TimeToLook = Timeout.InfiniteTimeSpan };
        var output = new StringWriter();
        Repl.Run(new StringReader("(go (first 5))\n"), output, own);
        Assert.Equal(1, Reports(output.ToString()));
    }

    [Fact]
    public async Task A_long_running_program_is_told_without_ending()
    {
        using var own = new Evaluator { TimeToLook = TimeSpan.FromMilliseconds(20) };
        var told = new TaskCompletionSource<string>();
        own.UnseenFailed = said => told.TrySetResult(said);
        own.EvalAll("(go (first 5))");
        var said = await told.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.StartsWith("A go block failed", said);
    }
}
