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
        (define-async (parked? ch takes puts i)
          (let (info (chan-info ch))
            (cond (and (= takes (get info :pending-takes)) (= puts (get info :pending-puts))) true
                  (> i 2000) false
                  :else (do (await (chan-take (timeout 1))) (await (parked? ch takes puts (inc i)))))))
        """;

    [Fact]
    public async Task A_killed_taker_does_not_swallow_the_next_value() =>
        Assert.Equal("(true 0 7)", await Run(Parked + """
            (define ch (chan))
            (define p (spawn (async-lambda () (<! ch))))
            (define up (await (parked? ch 1 0 0)))
            (exit p :kill)
            (await (wait-exit p))
            (define pending (get (chan-info ch) :pending-takes))
            (define sender (chan-put ch 7))
            (list up pending (await (chan-take ch)))
            """));

    [Fact]
    public async Task A_killed_putter_does_not_deliver_later() =>
        Assert.Equal("(true 0 nil)", await Run(Parked + """
            (define ch (chan))
            (define p (spawn (async-lambda () (>! ch 1))))
            (define up (await (parked? ch 0 1 0)))
            (exit p :kill)
            (await (wait-exit p))
            (define pending (get (chan-info ch) :pending-puts))
            (list up pending (poll! ch))
            """));

    [Fact]
    public async Task A_killed_select_withdraws_every_registration() =>
        Assert.Equal("(true 0 0 0 0)", await Run(Parked + """
            (define a (chan))
            (define b (chan))
            (define p (spawn (async-lambda () (select ((<! a) v v) ((>! b 1) _ 1)))))
            (define up (await (parked? a 1 0 0)))
            (exit p :kill)
            (await (wait-exit p))
            (list up (get (chan-info a) :pending-takes) (get (chan-info a) :pending-puts)
                  (get (chan-info b) :pending-takes) (get (chan-info b) :pending-puts))
            """));

    [Fact]
    public async Task A_process_that_exits_by_error_while_parked_elsewhere_leaves_nothing() =>
        Assert.Equal("(true 0)", await Run(Parked + """
            (define ch (chan))
            (define p (spawn (async-lambda () (alts (list ch)))))
            (define up (await (parked? ch 1 0 0)))
            (exit p :boom)
            (await (wait-exit p))
            (list up (get (chan-info ch) :pending-takes))
            """));

    [Fact]
    public async Task A_linked_exit_withdraws_the_wait() =>
        Assert.Equal("(true 0)", await Run(Parked + """
            (define ch (chan))
            (define p (spawn (async-lambda () (spawn-link (async-lambda () (<! ch))) (receive m m))))
            (define up (await (parked? ch 1 0 0)))
            (exit p :kill)
            (await (wait-exit p))
            (define settled (await (parked? ch 0 0 0)))
            (list up (get (chan-info ch) :pending-takes))
            """));

    [Fact]
    public async Task Supervisor_style_restarts_leave_no_handlers() =>
        Assert.Equal("(true 0 0)", await Run(Parked + """
            (define ch (chan))
            (define-async (churn n)
              (if (zero? n) true
                  (let (p (spawn (async-lambda () (<! ch))))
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
            (define ch (chan))
            (define ps (apply list (map (lambda (i) (spawn (async-lambda () (if (even? i) (<! ch) (>! ch i))))) (range 60))))
            (await (parked? ch 30 30 0))
            (doseq (i (range 60)) (exit (nth (mod (* i 7) 60) ps) :kill))
            (doseq (p ps) (await (wait-exit p)))
            (list (await (parked? ch 0 0 0)) (get (chan-info ch) :pending-takes) (get (chan-info ch) :pending-puts))
            """));

    [Fact]
    public async Task A_killed_pump_leaves_the_channel_to_the_next_taker() =>
        Assert.Equal("(true 0 5)", await Run(Parked + """
            (define ch (chan))
            (define sink (spawn (async-lambda () (receive m m))))
            (define pump (forward ch sink))
            (define up (await (parked? ch 1 0 0)))
            (exit pump :kill)
            (await (wait-exit pump))
            (define pending (get (chan-info ch) :pending-takes))
            (define sender (chan-put ch 5))
            (list up pending (await (chan-take ch)))
            """));

    [Fact]
    public async Task A_process_waiting_on_a_go_block_that_parks_is_withdrawn_when_killed() =>
        Assert.Equal("(true 0 3)", await Run(Parked + """
            (define ch (chan))
            (define p (spawn (async-lambda () (await (go (<! ch))))))
            (define up (await (parked? ch 1 0 0)))
            (exit p :kill)
            (await (wait-exit p))
            (define pending (get (chan-info ch) :pending-takes))
            (define sender (chan-put ch 3))
            (list up pending (await (chan-take ch)))
            """));

    [Fact]
    public async Task A_take_with_its_own_token_is_still_cancelled_by_it() =>
        Assert.Equal("(true :normal)", await Run(Parked + """
            (define ch (chan))
            (define source (new System.Threading.CancellationTokenSource))
            (define p (spawn (async-lambda () (try (await (chan-take ch (.Token source))) (catch System.Exception e :cancelled)))))
            (define up (await (parked? ch 1 0 0)))
            (.Cancel source)
            (list up (await (wait-exit p)))
            """));
}
