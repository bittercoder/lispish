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

    // ---- select

    [Fact]
    public async Task Select_runs_the_clause_of_the_channel_that_gives_a_value() =>
        Assert.Equal("(:from-b 5)", await Run("""
            (define a (chan 1)) (define b (chan 1))
            (offer! b 5)
            (await (go (select ((<! a) v (list :from-a v))
                               ((<! b) v (list :from-b v)))))
            """));

    [Fact]
    public async Task Select_binds_the_channel_as_well_when_the_binding_is_a_pair() =>
        Assert.Equal("(5 true)", await Run("""
            (define a (chan 1)) (define b (chan 1))
            (offer! b 5)
            (await (go (select ((<! a) (v ch) (list v (equals ch a)))
                               ((<! b) (v ch) (list v (equals ch b))))))
            """));

    [Fact]
    public async Task A_bare_channel_expression_is_a_take() =>
        Assert.Equal("9", await Run("""
            (define a (chan 1))
            (offer! a 9)
            (await (go (select (a v v))))
            """));

    [Fact]
    public async Task A_put_clause_binds_whether_it_was_accepted() =>
        Assert.Equal("(:put true 3)", await Run("""
            (define a (chan)) (define b (chan 1))
            (await (go (select ((<! a) v (list :take v))
                               ((>! b 3) ok (list :put ok (poll! b))))))
            """));

    [Fact]
    public async Task A_put_to_a_closed_channel_is_false() =>
        Assert.Equal("false", await Run("""
            (define b (chan)) (close! b)
            (await (go (select ((>! b 3) ok ok))))
            """));

    [Fact]
    public async Task A_take_from_a_closed_channel_is_nil() =>
        Assert.Equal("(:closed)", await Run("""
            (define a (chan)) (close! a)
            (list (await (go (select ((<! a) v (if (nil? v) :closed v))))))
            """));

    [Fact]
    public async Task A_timeout_clause_ends_the_wait() =>
        Assert.Equal(":timed-out", await Run("""
            (define a (chan))
            (await (go (select ((<! a) v v)
                               ((timeout 20) _ :timed-out))))
            """));

    [Fact]
    public async Task The_default_clause_runs_when_nothing_is_ready() =>
        Assert.Equal("(:nothing :value)", await Run("""
            (define a (chan 1))
            (list (await (go (select ((<! a) v v) (:default :nothing))))
                  (do (offer! a :value) (await (go (select ((<! a) v v) (:default :nothing))))))
            """));

    [Fact]
    public async Task Priority_prefers_the_earlier_clause() =>
        Assert.Equal("(:a :a :a :a :a)", await Run("""
            (define a (chan 5)) (define b (chan 5))
            (doseq (i (range 5)) (offer! a :a) (offer! b :b))
            (define got (atom '()))
            (doseq (i (range 5))
              (let (v (await (go (select :priority ((<! a) v v) ((<! b) v v)))))
                (swap! got (lambda (l) (cons v l)))))
            (deref got)
            """));

    [Fact]
    public async Task Select_waits_for_both_sides_of_a_rendezvous_to_meet() =>
        Assert.Equal("(:sent :hello)", await Run("""
            (define c (chan)) (define idle (chan))
            (define sender (go (select ((>! c :hello) ok (if ok :sent :refused))
                                       ((<! idle) v :idle))))
            (define receiver (go (select ((<! c) v v) ((<! idle) v :idle))))
            (list (await sender) (await receiver))
            """));

    [Fact]
    public async Task A_channel_closed_with_an_error_throws_it_in_select() =>
        await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (define a (chan)) (close! a "boom")
            (await (go (select ((<! a) v v))))
            """));

    [Fact]
    public async Task Select_works_in_a_process_and_clause_bodies_can_await() =>
        Assert.Equal("(:got 1 :after)", await Run("""
            (define a (chan)) (define out (chan 1))
            (define worker (spawn (async-lambda ()
                                    (select ((<! a) v
                                             (>! out (list :got v (await (go :after))))))))) 
            (await (go (>! a 1)))
            (await (wait-exit worker))
            (poll! out)
            """));

    [Theory]
    [InlineData("(go (select ((<! (chan))))")]
    [InlineData("(await (go (select ((>! (chan)) ok ok))))")]
    [InlineData("(await (go (select (:default 1) (:default 2))))")]
    [InlineData("(alts (list))")]
    public async Task A_malformed_select_is_an_error(string source) =>
        await Assert.ThrowsAnyAsync<Exception>(() => Run(source));

    [Fact]
    public async Task A_select_of_only_a_default_runs_it() =>
        Assert.Equal(":x", await Run("(await (go (select (:default :x))))"));
}
