using Lispish;

namespace Lispish.Tests;

/// <summary>A process that ends while parked in a channel operation withdraws it.</summary>
[Collection(RunsAloneCollection.Name)]
public class ProcessCancellationTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 2 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    // Waits until the channel has n pending takes and m pending puts.
    private const string Parked = """
        (defn-async parked? [ch takes puts i]
          (let [info (chan-info ch)]
            (cond (and (= takes (get info :pending-takes)) (= puts (get info :pending-puts))) true
                  (> i 2000) false
                  :else (do (await (chan-take (timeout 1))) (await (parked? ch takes puts (inc i)))))))
        """;

    [Fact]
    public async Task A_killed_taker_does_not_swallow_the_next_value() =>
        Assert.Equal("(true 0 7)", await Run(Parked + """
            (def ch (chan))
            (def p (spawn (fn-async [] (<! ch))))
            (def up (await (parked? ch 1 0 0)))
            (exit p :kill)
            (await (wait-exit p))
            (def pending (get (chan-info ch) :pending-takes))
            (def sender (chan-put ch 7))
            (list up pending (await (chan-take ch)))
            """));

    [Fact]
    public async Task A_killed_putter_does_not_deliver_later() =>
        Assert.Equal("(true 0 nil)", await Run(Parked + """
            (def ch (chan))
            (def p (spawn (fn-async [] (>! ch 1))))
            (def up (await (parked? ch 0 1 0)))
            (exit p :kill)
            (await (wait-exit p))
            (def pending (get (chan-info ch) :pending-puts))
            (list up pending (poll! ch))
            """));

    [Fact]
    public async Task A_killed_select_withdraws_every_registration() =>
        Assert.Equal("(true 0 0 0 0)", await Run(Parked + """
            (def a (chan))
            (def b (chan))
            (def p (spawn (fn-async [] (select ((<! a) v v) ((>! b 1) _ 1)))))
            (def up (await (parked? a 1 0 0)))
            (exit p :kill)
            (await (wait-exit p))
            (list up (get (chan-info a) :pending-takes) (get (chan-info a) :pending-puts)
                  (get (chan-info b) :pending-takes) (get (chan-info b) :pending-puts))
            """));

    [Fact]
    public async Task A_process_that_exits_by_error_while_parked_elsewhere_leaves_nothing() =>
        Assert.Equal("(true 0)", await Run(Parked + """
            (def ch (chan))
            (def p (spawn (fn-async [] (alts (list ch)))))
            (def up (await (parked? ch 1 0 0)))
            (exit p :boom)
            (await (wait-exit p))
            (list up (get (chan-info ch) :pending-takes))
            """));

    [Fact]
    public async Task A_linked_exit_withdraws_the_wait() =>
        Assert.Equal("(true 0)", await Run(Parked + """
            (def ch (chan))
            (def p (spawn (fn-async [] (spawn-link (fn-async [] (<! ch))) (receive m m))))
            (def up (await (parked? ch 1 0 0)))
            (exit p :kill)
            (await (wait-exit p))
            (def settled (await (parked? ch 0 0 0)))
            (list up (get (chan-info ch) :pending-takes))
            """));

    [Fact]
    public async Task Supervisor_style_restarts_leave_no_handlers() =>
        Assert.Equal("(true 0 0)", await Run(Parked + """
            (def ch (chan))
            (defn-async churn [n]
              (if (zero? n) true
                  (let [p (spawn (fn-async [] (<! ch)))]
                    (await (parked? ch 1 0 0))
                    (exit p :kill)
                    (await (wait-exit p))
                    (await (churn (dec n))))))
            (await (churn 200))
            (list (await (parked? ch 0 0 0)) (get (chan-info ch) :pending-takes) (get (chan-info ch) :pending-puts))
            """));

    [Fact]
    public async Task Many_processes_killed_at_random_leave_the_channel_clean() =>
        Assert.Equal("(true 0 0)", await Run(Parked + """
            (def ch (chan))
            (def ps (apply list (map (fn [i] (spawn (fn-async [] (if (even? i) (<! ch) (>! ch i))))) (range 60))))
            (await (parked? ch 30 30 0))
            (doseq [i (range 60)] (exit (nth (mod (* i 7) 60) ps) :kill))
            (doseq [p ps] (await (wait-exit p)))
            (list (await (parked? ch 0 0 0)) (get (chan-info ch) :pending-takes) (get (chan-info ch) :pending-puts))
            """));

    [Fact]
    public async Task A_killed_pump_leaves_the_channel_to_the_next_taker() =>
        Assert.Equal("(true 0 5)", await Run(Parked + """
            (def ch (chan))
            (def sink (spawn (fn-async [] (receive m m))))
            (def pump (forward ch sink))
            (def up (await (parked? ch 1 0 0)))
            (exit pump :kill)
            (await (wait-exit pump))
            (def pending (get (chan-info ch) :pending-takes))
            (def sender (chan-put ch 5))
            (list up pending (await (chan-take ch)))
            """));

    [Fact]
    public async Task A_process_waiting_on_a_go_block_that_parks_is_withdrawn_when_killed() =>
        Assert.Equal("(true 0 3)", await Run(Parked + """
            (def ch (chan))
            (def p (spawn (fn-async [] (await (go (<! ch))))))
            (def up (await (parked? ch 1 0 0)))
            (exit p :kill)
            (await (wait-exit p))
            (def pending (get (chan-info ch) :pending-takes))
            (def sender (chan-put ch 3))
            (list up pending (await (chan-take ch)))
            """));

    [Fact]
    public async Task A_take_with_its_own_token_is_still_cancelled_by_it() =>
        Assert.Equal("(true :normal)", await Run(Parked + """
            (def ch (chan))
            (def source (new System.Threading.CancellationTokenSource))
            (def p (spawn (fn-async [] (try (await (chan-take ch (.Token source))) (catch System.Exception e :cancelled)))))
            (def up (await (parked? ch 1 0 0)))
            (.Cancel source)
            (list up (await (wait-exit p)))
            """));
}
