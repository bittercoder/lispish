using Lispish;

namespace Lispish.Tests;

/// <summary>The Lispish surface over Chan: making channels, chan-take, chan-put, the sugar, closing, introspection, and use in processes.</summary>
[Collection(RunsAloneCollection.Name)]
public class ChannelTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 1 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    // ---- making

    [Theory]
    [InlineData("(chan)", ":rendezvous", 0)]
    [InlineData("(chan 3)", ":fixed", 3)]
    [InlineData("(chan 3 :drop)", ":dropping", 3)]
    [InlineData("(chan 3 :slide)", ":sliding", 3)]
    [InlineData("(promise-chan)", ":promise", 1)]
    public async Task Each_kind_of_channel_says_what_it_is(string make, string kind, int capacity)
    {
        Assert.Equal(kind, await Run($"(get (chan-info {make}) :kind)"));
        Assert.Equal(capacity.ToString(), await Run($"(get (chan-info {make}) :capacity)"));
    }

    [Fact]
    public async Task A_channel_is_a_chan_and_prints_as_one()
    {
        Assert.Equal("(true false)", await Run("(list (chan? (chan)) (chan? 1))"));
        Assert.Equal("\"#<chan fixed 2>\"", await Run("(str (chan 2))"));
        Assert.Equal("\"#<chan rendezvous>\"", await Run("(str (chan))"));
    }

    [Theory]
    [InlineData("(chan 0 :drop)")]
    [InlineData("(chan 1 :other)")]
    [InlineData("(chan -1)")]
    [InlineData("(chan :a)")]
    public async Task A_bad_channel_is_an_error(string make) =>
        await Assert.ThrowsAsync<EvalException>(() => Run(make));

    // ---- putting and taking

    [Fact]
    public async Task A_buffered_channel_gives_values_back_in_order() =>
        Assert.Equal("(1 2 3)", await Run("""
            (define c (chan 3))
            (await (chan-put c 1)) (await (chan-put c 2)) (await (chan-put c 3))
            (list (await (chan-take c)) (await (chan-take c)) (await (chan-take c)))
            """));

    [Fact]
    public async Task The_sugar_is_await_of_the_operation() =>
        Assert.Equal("(true 7)", await Run("""
            (define-async (go-both)
              (let (c (chan 1))
                (list (>! c 7) (<! c))))
            (await (go-both))
            """));

    [Fact]
    public async Task A_rendezvous_put_waits_for_a_take() =>
        Assert.Equal("(:took 5)", await Run("""
            (define c (chan))
            (define putter (go (>! c 5) :put-done))
            (list :took (await (chan-take c)))
            """));

    [Fact]
    public async Task Putting_nil_is_an_error() =>
        await Assert.ThrowsAsync<EvalException>(() => Run("(chan-put (chan 1) nil)"));

    [Fact]
    public async Task Offer_and_poll_never_wait() =>
        Assert.Equal("(true false 1 nil)", await Run("""
            (define c (chan 1))
            (list (offer! c 1) (offer! c 2) (poll! c) (poll! c))
            """));

    [Fact]
    public async Task A_dropping_channel_keeps_the_first_and_a_sliding_the_last() =>
        Assert.Equal("((1 2) (2 3))", await Run("""
            (define d (chan 2 :drop))
            (define s (chan 2 :slide))
            (doseq (x '(1 2 3)) (offer! d x) (offer! s x))
            (list (list (poll! d) (poll! d)) (list (poll! s) (poll! s)))
            """));

    [Fact]
    public async Task A_promise_gives_one_value_to_every_take() =>
        Assert.Equal("(1 1 1)", await Run("""
            (define p (promise-chan))
            (define early (chan-take p))
            (chan-put p 1)
            (chan-put p 2)
            (list (await early) (await (chan-take p)) (poll! p))
            """));

    // ---- closing

    [Fact]
    public async Task A_closed_channel_gives_what_is_buffered_then_nil() =>
        Assert.Equal("(1 nil true false)", await Run("""
            (define c (chan 2))
            (offer! c 1)
            (define first-close (close! c))
            (list (await (chan-take c)) (await (chan-take c)) first-close (close! c))
            """));

    [Fact]
    public async Task A_put_to_a_closed_channel_is_false() =>
        Assert.Equal("(false false)", await Run("""
            (define c (chan 2))
            (close! c)
            (list (await (chan-put c 1)) (offer! c 1))
            """));

    [Fact]
    public async Task A_close_error_is_thrown_to_takers_after_the_buffer_is_drained() =>
        Assert.Equal("(1 \"caught boom\")", await Run("""
            (define c (chan 2))
            (offer! c 1)
            (close! c (new System.InvalidOperationException "boom"))
            (define-async (read)
              (let (a (<! c))
                (list a (try (<! c) (catch System.InvalidOperationException e (str "caught " (.Message e)))))))
            (await (read))
            """));

    [Fact]
    public async Task A_waiting_take_gets_the_close_error()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => Run("""
            (define c (chan))
            (define t (chan-take c))
            (close! c "stopped")
            (await t)
            """));
    }

    // ---- go, timeout, helpers

    [Fact]
    public async Task Go_runs_a_body_as_a_task_and_gives_its_value() =>
        Assert.Equal("6", await Run("(await (go (+ 1 2 3)))"));

    [Fact]
    public async Task Timeout_is_a_channel_that_closes() =>
        Assert.Equal("(nil true)", await Run("""
            (define t (timeout 20))
            (list (await (chan-take t)) (get (chan-info t) :closed?))
            """));

    [Fact]
    public async Task Onto_chan_puts_a_collection_and_closes() =>
        Assert.Equal("((1 2 3) nil)", await Run("""
            (define c (chan 1))
            (define-async (read) (list (list (<! c) (<! c) (<! c)) (<! c)))
            (onto-chan! c '(1 2 3))
            (await (read))
            """));

    [Fact]
    public async Task Onto_chan_can_keep_the_channel_open() =>
        Assert.Equal("(false 1)", await Run("""
            (define c (chan 5))
            (await (onto-chan! c '(1) :keep-open))
            (list (get (chan-info c) :closed?) (poll! c))
            """));

    [Fact]
    public async Task To_chan_gives_a_closed_channel_of_the_items() =>
        Assert.Equal("(1 2 nil)", await Run("""
            (define c (to-chan '(1 2)))
            (define-async (read) (list (<! c) (<! c) (<! c)))
            (await (read))
            """));

    [Fact]
    public async Task Doseq_chan_loops_until_closed() =>
        Assert.Equal("(1 2 3)", await Run("""
            (define c (to-chan '(1 2 3)))
            (define seen (atom '()))
            (define-async (drain) (doseq-chan (x c) (swap! seen (lambda (l) (concat l (list x))))))
            (await (drain))
            (deref seen)
            """));

    [Fact]
    public async Task Doseq_chan_can_accumulate_a_result() =>
        Assert.Equal("6", await Run("""
            (define c (to-chan '(1 2 3)))
            (define-async (sum)
              (let (total (atom 0))
                (doseq-chan (x c) (swap! total (lambda (n) (+ n x))))
                (deref total)))
            (await (sum))
            """));

    [Fact]
    public async Task To_chan_closes_the_channel_when_an_item_cannot_be_put() =>
        Assert.Equal("(1 :error)", await Run("""
            (define c (to-chan (list 1 nil 3)))
            (define-async (read) (list (<! c) (try (<! c) (catch System.Exception e :error))))
            (await (read))
            """));

    [Fact]
    public async Task Doseq_chan_can_take_a_long_stream()
    {
        Assert.Equal("50000", await Run("""
            (define c (chan 100))
            (go (onto-chan! c (range 50000)))
            (define n (atom 0))
            (define-async (count-all) (doseq-chan (x c) (swap! n inc)) (deref n))
            (await (count-all))
            """));
    }

    [Theory]
    [InlineData("(chan 3 :fixed)")]
    [InlineData("(chan-take)")]
    public async Task A_bad_call_is_an_error(string call) =>
        await Assert.ThrowsAsync<EvalException>(() => Run(call));

    [Fact]
    public async Task A_long_timeout_does_not_close_at_once() =>
        Assert.Equal("false", await Run("(get (chan-info (timeout 9999999999)) :closed?)"));

    // ---- introspection

    [Fact]
    public async Task Chan_info_counts_what_happened() =>
        Assert.Equal("(:sliding 2 2 0 0 false nil 3 0 1)", await Run("""
            (define c (chan 2 :slide))
            (doseq (x '(1 2 3)) (offer! c x))
            (let (i (chan-info c))
              (map (lambda (k) (get i k))
                   '(:kind :capacity :count :pending-puts :pending-takes :closed? :error :in :out :dropped)))
            """));

    [Fact]
    public async Task Chan_info_shows_waiting_operations_and_the_error()
    {
        Assert.Equal("(1 1 1)", await Run("""
            (define c (chan))
            (define t (chan-take c))
            (define d (chan))
            (define p (chan-put d 1))
            (list (get (chan-info c) :pending-takes) (get (chan-info d) :pending-puts) 1)
            """));
        Assert.Equal("true", await Run("""
            (define c (chan 1))
            (close! c (new System.InvalidOperationException "x"))
            (instance? (typeof System.InvalidOperationException) (get (chan-info c) :error))
            """));
    }

    // ---- processes

    [Fact]
    public async Task Channel_operations_work_inside_a_process() =>
        Assert.Equal("(1 2 3)", await Run("""
            (define in (chan))
            (define out (chan 3))
            (define worker (spawn (async-lambda ()
                                    (doseq-chan (x in) (>! out x)))))
            (await (go (doseq (x '(1 2 3)) (>! in x)) (close! in)))
            (await (wait-exit worker))
            (list (poll! out) (poll! out) (poll! out))
            """));

    [Fact]
    public async Task Two_processes_talk_through_a_channel() =>
        Assert.Equal("(10 20 30)", await Run("""
            (define c (chan))
            (define results (chan 3))
            (define producer (spawn (async-lambda () (doseq (x '(1 2 3)) (>! c (* x 10))) (close! c))))
            (define consumer (spawn (async-lambda () (doseq-chan (v c) (>! results v)))))
            (await (wait-exit consumer))
            (list (poll! results) (poll! results) (poll! results))
            """));

    [Fact]
    public async Task A_channel_can_be_sent_to_and_captured_by_a_process_under_strict_sharing() =>
        Assert.Equal("(:sent :captured)", await Run("""
            (sharing-check :strict)
            (define c (chan 2))
            (define worker (spawn (async-lambda (ch) (>! ch :sent)) c))
            (await (wait-exit worker))
            (define taken (await (chan-take c)))
            (define capturer (spawn (async-lambda () (>! c :captured))))
            (await (wait-exit capturer))
            (list taken (poll! c))
            """));

    [Fact]
    public async Task A_channel_is_immutable_for_sharing() =>
        Assert.Equal("true", await Run("(immutable? (chan 1))"));

    [Fact]
    public async Task A_process_can_receive_a_channel_in_a_message() =>
        Assert.Equal(":hello", await Run("""
            (sharing-check :strict)
            (define reply (chan 1))
            (define p (spawn (async-lambda ()
                               (receive ch (>! ch :hello)))))
            (send p reply)
            (await (chan-take reply))
            """));

    // ---- disposal

    [Fact]
    public async Task A_disposed_evaluator_with_channels_is_collected()
    {
        var weak = await Task.Run(async () =>
        {
            var evaluator = new Evaluator();
            await evaluator.EvalAllAsync("(define c (chan 2)) (define t (chan-take (chan))) (offer! c 1)");
            evaluator.Dispose();
            return new WeakReference(evaluator);
        });
        for (var i = 0; i < 10 && weak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.False(weak.IsAlive);
    }
}
