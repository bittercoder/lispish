namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class BlockingTakeTests
{
    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Fact]
    public void They_work_at_the_top_level_and_in_a_function_that_is_not_async()
    {
        Assert.Equal("(true 1)", Run("""
            (def ch (chan 1))
            (defn round-trip [x] (list (>!! ch x) (<!! ch)))
            (round-trip 1)
            """));
    }

    [Fact]
    public void They_wait_for_the_other_side()
    {
        Assert.Equal("2", Run("""
            (def in (chan))
            (def out (chan))
            (go (>! out (+ 1 (<! in))))
            (>!! in 1)
            (<!! out)
            """));
    }

    [Fact]
    public void A_closed_channel_gives_nil_and_takes_nothing()
    {
        Assert.Equal("(nil false)", Run("(def ch (chan)) (close! ch) (list (<!! ch) (>!! ch 1))"));
    }

    [Fact]
    public async Task A_host_that_never_waits_can_use_them_when_nothing_has_to_wait()
    {
        using var evaluator = new Evaluator();
        var result = await evaluator.EvalAllAsync("(def ch (chan 1)) (>!! ch 1) (<!! ch)");
        Assert.Equal("1", result.ToSyntax());
    }

    [Fact]
    public async Task A_host_that_never_waits_is_told_when_one_would_and_the_take_is_withdrawn()
    {
        using var evaluator = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(
            () => evaluator.EvalAllAsync("(def ch (chan 1))\n(<!! ch)"));
        Assert.Equal(
            """
            error: Cannot block here
              ┌─ input:2:6
              │
            2 │ (<!! ch)
              │      ^^ nothing has been put on this channel

            Use <! in an async function or a go block, which waits without blocking.
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error));
        var next = await evaluator.EvalAllAsync("(>!! ch 2) (<!! ch)");
        Assert.Equal("2", next.ToSyntax());
    }

    // Every process is on the one thread, so each of these hangs unless a blocked process hands it on.
    private static async Task<string> InProcesses(string source)
    {
        using var evaluator = new Evaluator { ProcessThreads = 1 };
        var run = Task.Run(() => evaluator.EvalAll(source).ToSyntax(), TestContext.Current.CancellationToken);
        return await run.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_process_that_blocks_lets_the_others_on_its_thread_run()
    {
        Assert.Equal("1", await InProcesses("""
            (def in (chan))
            (def out (chan))
            (spawn (fn [] (>!! out (<!! in))))
            (spawn (fn [] (>!! in 1)))
            (<!! out)
            """));
    }

    [Fact]
    public async Task Many_can_be_blocked_at_once_and_each_carries_on()
    {
        Assert.Equal("1275", await InProcesses("""
            (def in (chan))
            (def out (chan))
            (dotimes [i 50] (spawn (fn [] (>!! out (<!! in)))))
            (dotimes [i 50] (spawn (fn [] (>!! in (+ i 1)))))
            (def total (atom 0))
            (dotimes [i 50] (swap! total + (<!! out)))
            (deref total)
            """));
    }

    [Fact]
    public async Task A_process_can_block_on_its_own_go_block()
    {
        Assert.Equal("2", await InProcesses("""
            (def out (chan))
            (spawn (fn [] (>!! out (<!! (let [c (chan)] (go (>! c 2)) c)))))
            (<!! out)
            """));
    }

    [Fact]
    public async Task A_blocked_process_can_be_killed_and_its_take_is_withdrawn()
    {
        Assert.Equal("(:killed 0 false)", await InProcesses("""
            (def ch (chan))
            (def ran (atom false))
            (def p (spawn (fn [] (<!! ch) (reset! ran true))))
            (defn waiting [] (get (chan-info ch) :pending-takes))
            (while (= (waiting) 0) (<! (timeout 5)))
            (def out (chan))
            (spawn (fn-async []
                     (monitor p)
                     (exit p :kill)
                     (>!! out (receive (list :down ref pid reason) reason))))
            (def down (<!! out))
            (list down (waiting) (deref ran))
            """));
    }

    [Fact]
    public async Task An_evaluator_can_be_disposed_with_processes_blocked()
    {
        var evaluator = new Evaluator { ProcessThreads = 1 };
        evaluator.EvalAll("""
            (def ch (chan))
            (dotimes [i 3] (spawn (fn [] (<!! ch))))
            (while (< (get (chan-info ch) :pending-takes) 3) (<! (timeout 5)))
            """);
        var dispose = Task.Run(evaluator.Dispose, TestContext.Current.CancellationToken);
        await dispose.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
    }
}
