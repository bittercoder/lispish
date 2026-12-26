namespace Lispish.Tests;

// await outside any function: Eval waits for what is awaited, and EvalAsync gives a task instead.
public sealed class AsyncTopLevelTests : IDisposable
{
    private const string Setup = "(import Lispish.Tests.Awaitables :as A)\n(import Lispish.Tests.Threads :as T)\n";

    private readonly ScriptFolder _folder = new();
    private readonly Evaluator _evaluator = new();
    private readonly string _gate = Guid.NewGuid().ToString();

    public AsyncTopLevelTests() => _evaluator.EvalAll(Setup);
    public void Dispose() => _folder.Dispose();

    private string Run(string source) => _evaluator.EvalAll(source).ToSyntax();

    private string FileNamed(string name, string source) =>
        "\"" + _folder.Write(name, source).Replace("\\", "\\\\") + "\"";

    private string Gated => $"(await (T:Gate \"{_gate}\"))";

    [Theory]
    [InlineData("(await (A:Later 1))", "1")]
    [InlineData("(+ 1 (await (A:Later 2)))", "3")]
    [InlineData("(def x (await (A:Later 4))) x", "4")]
    [InlineData("(-> (A:Later 5) await (+ 1))", "6")]
    [InlineData("(defn-async f [] (await (A:Later 7))) (await (f))", "7")]
    [InlineData("(def s (new System.Text.StringBuilder)) (dotimes [i 3] (.Append s (await (A:Later i)))) (.ToString s)", "\"012\"")]
    [InlineData("(defmacro later [x] `(await (A:Later ~x))) (later 8)", "8")]
    [InlineData("(let [r nil] (try (await (A:Fails)) (catch System.InvalidOperationException e :caught)))", ":caught")]
    public void Eval_waits_at_the_top_level(string source, string expected) => Assert.Equal(expected, Run(source));

    [Theory]
    [InlineData("[(await (A:Later 1))]", "[1]")]
    [InlineData("{:a (await (A:Later 2))}", "{:a 2}")]
    [InlineData("#{(await (A:Later 3))}", "#{3}")]
    [InlineData("[[{:a (await (A:Later 4))}]]", "[[{:a 4}]]")]
    [InlineData("(awaits? '[(await x)])", "true")]
    [InlineData("(awaits? '[x])", "false")]
    [InlineData("(defn-async f [] (.ToString (.Append (new System.Text.StringBuilder) [(await (A:Later 5))]))) (await (f))", "\"[5]\"")]
    public async Task An_await_in_a_literal_is_waited_for(string source, string expected)
    {
        Assert.Equal(expected, Run(source));
        using var other = new Evaluator();
        Assert.Equal(expected, (await other.EvalAllAsync(Setup + source)).ToSyntax());
    }

    private const string Channel = "(def ch (chan 3)) (offer! ch 1) (offer! ch 2) (close! ch) ";

    // The core library's macros that await work there too, as a macro of the program's does.
    [Theory]
    [InlineData("(<! ch)", "1")]
    [InlineData("(+ (<! ch) (<! ch))", "3")]
    [InlineData("(def x (<! ch)) x", "1")]
    [InlineData("(let [out (chan 1)] (list (>! out 5) (<! out)))", "(true 5)")]
    [InlineData("(select ((<! ch) v v))", "1")]
    [InlineData("(def seen (atom 0)) (doseq-chan [x ch] (swap! seen + x)) (deref seen)", "3")]
    [InlineData("(def seen (atom 0)) (dotimes [i 2] (swap! seen + (<! ch))) (deref seen)", "3")]
    [InlineData("(delay-async 1) :done", ":done")]
    public async Task The_core_macros_that_await_work_at_the_top_level(string source, string expected)
    {
        Assert.Equal(expected, Run(Channel + source));
        using var other = new Evaluator();
        Assert.Equal(expected, (await other.EvalAllAsync(Channel + source)).ToSyntax());
    }

    [Fact]
    public void Eval_does_not_wait_for_a_function_that_awaits() =>
        Assert.Throws<EvalException>(() => Run("(defn f [] (await (A:Later 1))) (f)"));

    [Fact]
    public void A_macro_is_expanded_once_where_there_is_nothing_to_await() =>
        Assert.Equal("\"x\"", Run(
            "(def s (new System.Text.StringBuilder)) (defmacro m [] (.Append s \"x\") 0) (m) (.ToString s)"));

    [Theory]
    [InlineData("load")]
    [InlineData("require")]
    public void A_loaded_file_can_await(string how)
    {
        var file = FileNamed("a.lsp", "(def x (await (A:Later 1)))");
        Assert.Equal("1", Run($"({how} {file}) x"));
    }

    [Fact]
    public void A_script_and_a_module_can_await()
    {
        _folder.Write("m.lsp",
            "(module m (export x)) (import Lispish.Tests.Awaitables :as A) (def x (await (A:LaterValue 2)))");
        _folder.Write("main.lsp", "(require \"m.lsp\" :as m)\n(.Append log (await (Lispish.Tests.Awaitables:Later m/x)))");
        Assert.Equal((0, "2", ""), _folder.Run("main.lsp"));
    }

    [Fact]
    public async Task EvalAsync_gives_a_task_rather_than_waiting()
    {
        var task = _evaluator.EvalAllAsync($"(def x 1) {Gated} (+ x 1)");
        Assert.False(task.IsCompleted);
        Threads.Open(_gate);
        Assert.Equal("2", (await task).ToSyntax());
    }

    [Fact]
    public async Task A_using_at_a_top_level_that_awaits_disposes_asynchronously()
    {
        var task = _evaluator.EvalAllAsync($"(using [a (T:ClosesAt \"{_gate}\")] (await (A:Done))) 1");
        Assert.False(task.IsCompleted);
        Threads.Open(_gate);
        Assert.Equal("1", (await task).ToSyntax());
    }

    [Fact]
    public async Task EvalAsync_takes_an_expression()
    {
        Assert.Equal("3", (await _evaluator.EvalAsync(Parser.Parse("(+ 1 2)"))).ToSyntax());
        await Assert.ThrowsAsync<EvalException>(() => _evaluator.EvalAsync(Parser.Parse("(nothing)")));
    }

    [Theory]
    [InlineData("(load FILE)")]
    [InlineData("(require FILE)")]
    [InlineData("(def y (load FILE))")]
    [InlineData("(when true (list (load FILE)))")]
    [InlineData("(defn-async f [] (require FILE)) (await (f))")]
    public async Task EvalAsync_does_not_wait_for_a_file_that_awaits(string source)
    {
        var file = FileNamed("a.lsp", $"{Gated}\n(def x 5)");
        var task = _evaluator.EvalAllAsync(source.Replace("FILE", file));
        Assert.False(task.IsCompleted);
        Threads.Open(_gate);
        await task;
        Assert.Equal("5", Run("x"));
    }

    [Fact]
    public async Task EvalAsync_does_not_wait_for_a_module_that_requires_another()
    {
        FileNamed("inner.lsp", $"(module inner (export x)) {Gated} (def x 6)");
        var outer = FileNamed("outer.lsp", "(module outer (export y)) (require \"inner.lsp\" :as i) (def y i/x)");
        var task = _evaluator.EvalAllAsync($"(require {outer} :as o) o/y");
        Assert.False(task.IsCompleted);
        Threads.Open(_gate);
        Assert.Equal("6", (await task).ToSyntax());
    }

    [Fact]
    public async Task A_file_being_required_is_waited_for_by_others_that_require_it()
    {
        var file = FileNamed("a.lsp", $"{Gated}\n(def x 7)");
        var first = _evaluator.EvalAllAsync($"(require {file}) x");
        var second = _evaluator.EvalAllAsync($"(require {file}) x");
        Assert.False(second.IsCompleted);
        Threads.Open(_gate);
        Assert.Equal("7", (await first).ToSyntax());
        Assert.Equal("7", (await second).ToSyntax());
    }

    [Fact]
    public async Task A_file_that_requires_itself_after_awaiting_is_an_error()
    {
        var file = FileNamed("a.lsp", "(await (A:LaterDone))\n(require \"a.lsp\")");
        var error = await Assert.ThrowsAsync<EvalException>(() => _evaluator.EvalAllAsync($"(require {file})"));
        Assert.Contains("circular", error.Message);
    }

    // As on a UI thread, or under a test runner: what is posted runs elsewhere, on a thread that knows nothing of
    // the code that was being loaded.
    private sealed class PostsElsewhere : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => new Thread(() => d(state)) { IsBackground = true }.Start();
    }

    [Fact]
    public void A_file_that_requires_itself_is_still_found_where_there_is_a_synchronization_context()
    {
        var file = FileNamed("a.lsp", $"{Gated}\n(require \"a.lsp\")");
        var before = SynchronizationContext.Current;
        Task<SExprBase> task;
        SynchronizationContext.SetSynchronizationContext(new PostsElsewhere());
        try
        {
            task = _evaluator.EvalAllAsync($"(require {file})");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        Threads.Open(_gate);
        var finished = ((IAsyncResult)task).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(10));
        Assert.True(finished, "require waited for itself");
        Assert.Contains("circular", task.Exception!.InnerException!.Message);
    }

    [Theory]
    [InlineData("load")]
    [InlineData("require")]
    public async Task A_function_called_from_EvalAsync_cannot_load_a_file_that_awaits(string how)
    {
        var file = FileNamed("a.lsp", $"{Gated}");
        var error = await Assert.ThrowsAsync<EvalException>(
            () => _evaluator.EvalAllAsync($"(defn f [] ({how} {file})) (f)"));
        Assert.Contains("cannot wait", error.Message);
    }
}
