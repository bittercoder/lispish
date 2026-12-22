using Lispish;

namespace Lispish.Tests;

/// <summary>alts and select: choosing between channel operations so that exactly one happens.</summary>
[Collection(RunsAloneCollection.Name)]
public class SelectTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 2 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    // ---- alts

    [Fact]
    public async Task Alts_takes_from_the_channel_that_is_ready() =>
        Assert.Equal("(7 true)", await Run("""
            (define a (chan 1)) (define b (chan 1))
            (offer! b 7)
            (let (r (await (alts (list a b))))
              (list (nth 0 r) (equals (nth 1 r) b)))
            """));

    [Fact]
    public async Task Alts_puts_to_the_channel_that_has_room() =>
        Assert.Equal("(true true 5)", await Run("""
            (define a (chan)) (define b (chan 1))
            (let (r (await (alts (list #(a 4) #(b 5)))))
              (list (nth 0 r) (equals (nth 1 r) b) (poll! b)))
            """));

    [Fact]
    public async Task Alts_waits_for_a_value_to_arrive() =>
        Assert.Equal("(:x true)", await Run("""
            (define a (chan)) (define b (chan))
            (go (await (chan-take (timeout 20))) (>! b :x))
            (let (r (await (alts (list a b))))
              (list (nth 0 r) (equals (nth 1 r) b)))
            """));

    [Fact]
    public async Task Priority_picks_the_first_ready_operation() =>
        Assert.Equal("(:a)", await Run("""
            (define a (chan 1)) (define b (chan 1))
            (offer! a :a) (offer! b :b)
            (list (nth 0 (await (alts (list a b) :priority true))))
            """));

    [Fact]
    public async Task Without_priority_every_ready_operation_gets_chosen_sometimes() =>
        Assert.Equal("2", await Run("""
            (define a (chan 1)) (define b (chan 1))
            (define seen (atom #{}))
            (doseq (i (range 200))
              (offer! a :a) (offer! b :b)
              (let (r (await (alts (list a b))))
                (swap! seen (lambda (s) (conj s (nth 0 r))))
                (poll! a) (poll! b)))
            (count (deref seen))
            """));

    [Fact]
    public async Task Default_is_given_when_nothing_is_ready() =>
        Assert.Equal("#(:none :default)", await Run("""
            (define a (chan))
            (await (alts (list a #(a 1)) :default :none))
            """));

    [Fact]
    public async Task Default_is_not_used_when_something_is_ready() =>
        Assert.Equal("(1 true)", await Run("""
            (define a (chan 1))
            (offer! a 1)
            (let (r (await (alts (list a) :default :none))) (list (nth 0 r) (equals (nth 1 r) a)))
            """));

    [Fact]
    public async Task A_closed_channel_is_ready_and_gives_nil_to_a_take_and_false_to_a_put() =>
        Assert.Equal("(nil false)", await Run("""
            (define a (chan)) (define b (chan))
            (close! a) (close! b)
            (list (nth 0 (await (alts (list a) :default :none)))
                  (nth 0 (await (alts (list #(b 1)) :default :none))))
            """));

    [Fact]
    public async Task A_channel_closed_with_an_error_throws_it_on_take() =>
        await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (define a (chan))
            (close! a "boom")
            (await (alts (list a)))
            """));

    [Fact]
    public async Task A_nil_put_or_a_bad_operation_is_an_error()
    {
        await Assert.ThrowsAsync<EvalException>(() => Run("(alts (list #((chan) nil)))"));
        await Assert.ThrowsAsync<EvalException>(() => Run("(alts (list 5))"));
        await Assert.ThrowsAsync<EvalException>(() => Run("(alts 5)"));
        await Assert.ThrowsAsync<EvalException>(() => Run("(alts (list (chan)) :bogus 1)"));
    }

    [Fact]
    public async Task Two_selects_meet_on_a_rendezvous_channel() =>
        Assert.Equal("(:hello true)", await Run("""
            (define c (chan)) (define other (chan))
            (define taker (go (nth 0 (await (alts (list other c))))))
            (define putter (go (nth 0 (await (alts (list #(c :hello) other))))))
            (list (await taker) (await putter))
            """));

    [Fact]
    public async Task Losers_are_withdrawn_so_nothing_stays_pending() =>
        Assert.Equal("(0 0 0 0 1000)", await Run("""
            (define a (chan)) (define b (chan)) (define c (chan 1000))
            (doseq (i (range 1000))
              (offer! c i)
              (await (alts (list a b #(a 1) #(b 1) c))))
            (list (get (chan-info a) :pending-takes) (get (chan-info a) :pending-puts)
                  (get (chan-info b) :pending-takes) (get (chan-info b) :pending-puts)
                  (get (chan-info c) :out))
            """));

    [Fact]
    public async Task Many_competing_selectors_each_take_a_value_exactly_once()
    {
        var result = await Run("""
            (define a (chan)) (define b (chan))
            (define out (chan 400))
            (define workers
              (apply list (map (lambda (n)
                     (go (doseq (i (range 5))
                           (let (r (await (alts (list a b))))
                             (>! out (nth 0 r))))))
                   (range 40))))
            (define feeder
              (go (doseq (i (range 200))
                    (await (alts (list #(a i) #(b (+ i 1000))))))))
            (await feeder)
            (doseq (w workers) (await w))
            (define got (atom '()))
            (doseq (i (range 200)) (swap! got (lambda (l) (cons (poll! out) l))))
            (list (count (deref got)) (count (reduce conj #{} (deref got)))
                  (get (chan-info a) :pending-takes) (get (chan-info b) :pending-takes)
                  (get (chan-info a) :pending-puts) (get (chan-info b) :pending-puts))
            """);
        Assert.Equal("(200 200 0 0 0 0)", result);
    }

    [Fact]
    public async Task Cancelling_a_select_withdraws_its_operations()
    {
        var a = Chan.Rendezvous();
        var b = Chan.Rendezvous();
        using var cts = new CancellationTokenSource();
        var task = ChanSelect.Run([new ChanOp(a), new ChanOp(b, 1L)], priority: false, useDefault: false, cts.Token);
        Assert.Equal((1, 1), (a.PendingTakes, b.PendingPuts));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal((0, 0), (a.PendingTakes, b.PendingPuts));
    }

    [Fact]
    public async Task Alts_works_in_a_process() =>
        Assert.Equal("(:b)", await Run("""
            (define a (chan)) (define b (chan)) (define out (chan 1))
            (define worker (spawn (async-lambda ()
                                    (>! out (nth 0 (await (alts (list a b))))))))
            (await (go (>! b :b)))
            (await (wait-exit worker))
            (list (poll! out))
            """));
}
