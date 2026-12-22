#pragma warning disable xUnit1051 // These tests bound their waits with their own time limit.
using Lispish;

namespace Lispish.Tests;

/// <summary>ch/mult and ch/pub: fan-out of one channel to many, with taps and subscriptions.</summary>
[Collection(RunsAloneCollection.Name)]
public class BroadcastTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 1 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    private const string AwaitAll = "(define-async (await-all rs) (let (out (atom '())) (doseq (r rs) (let (v (await r)) (swap! out (lambda (l) (cons v l))))) (reverse (deref out)))) ";

    private const string Drain = "(define-async (drain ch) (let (out (atom '())) (doseq-chan (x ch) (swap! out (lambda (l) (cons x l)))) (reverse (deref out)))) ";

    [Fact]
    public async Task Every_tap_gets_every_item_in_order()
    {
        Assert.Equal("((1 2 3) (1 2 3) (1 2 3))", await Run(AwaitAll + Drain + @"
            (define src (chan))
            (define m (ch/mult src))
            (define readers (apply vector (map (lambda (_) (drain (ch/tap m))) (range 3))))
            (onto-chan! src '(1 2 3))
            (await (await-all readers))"));
    }

    [Fact]
    public async Task A_slow_tap_holds_back_the_others()
    {
        Assert.Equal("(1 1 1 true 2)", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define slow (ch/tap m))
            (define fast (ch/tap m :buffer 5))
            (await (chan-put src 1))
            (define later (chan-put src 2))
            (define first-fast (await (go (<! fast))))
            (define held (get (chan-info src) :pending-puts))
            (define first-slow (await (go (<! slow))))
            (list first-fast held first-slow (await later) (await (go (<! fast))))"));
    }

    [Fact]
    public async Task A_buffered_tap_does_not_stall_the_others_for_its_capacity()
    {
        Assert.Equal("(1 2 3)", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define lazy (ch/tap m :buffer 5))
            (define fast (ch/tap m))
            (go (doseq (x '(1 2 3)) (>! src x)))
            (await (go (list (<! fast) (<! fast) (<! fast))))"));
    }

    [Fact]
    public async Task A_tap_added_late_sees_only_later_items()
    {
        Assert.Equal("(2 3)", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define probe (ch/tap m :buffer 3))
            (await (chan-put src 1))
            (await (go (<! probe)))
            (define late (ch/tap m :buffer 3))
            (await (chan-put src 2))
            (await (chan-put src 3))
            (close! src)
            (await (go (list (<! late) (<! late))))"));
    }

    [Fact]
    public async Task Items_with_no_taps_are_dropped()
    {
        Assert.Equal("7", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (await (chan-put src 1))
            (await (chan-put src 2))
            (define t (ch/tap m :buffer 1))
            (await (chan-put src 7))
            (await (go (<! t)))"));
    }

    [Fact]
    public async Task Untap_stops_delivery_without_closing_the_tap()
    {
        Assert.Equal("(1 false)", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define t (ch/tap m :buffer 4))
            (define probe (ch/tap m))
            (await (chan-put src 1))
            (await (go (<! probe)))
            (ch/untap m t)
            (await (chan-put src 2))
            (await (go (<! probe)))
            (list (get (chan-info t) :count) (get (chan-info t) :closed?))"));
    }

    [Fact]
    public async Task Untap_frees_a_mult_held_by_that_tap()
    {
        Assert.Equal("(true 2)", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define stuck (ch/tap m))
            (define ok (ch/tap m :buffer 2))
            (await (chan-put src 1))
            (define later (chan-put src 2))
            (ch/untap m stuck)
            (await (go (list (await later) (do (<! ok) (<! ok)))))"));
    }

    [Fact]
    public async Task Untap_all_removes_every_tap()
    {
        Assert.Equal("(1 false)", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define a (ch/tap m :buffer 4))
            (define probe (ch/tap m))
            (await (chan-put src 1))
            (await (go (<! probe)))
            (ch/untap-all m)
            (await (chan-put src 2))
            (await (chan-put src 3))
            (list (get (chan-info a) :count) (get (chan-info probe) :closed?))"));
    }

    [Fact]
    public async Task A_closed_tap_is_removed()
    {
        Assert.Equal("(1 2)", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define a (ch/tap m))
            (define b (ch/tap m :buffer 4))
            (close! a)
            (await (chan-put src 1))
            (await (chan-put src 2))
            (await (go (list (<! b) (<! b))))"));
    }

    [Fact]
    public async Task Closing_the_source_closes_the_taps_unless_keep_open()
    {
        Assert.Equal("(true false)", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define a (ch/tap m))
            (define b (ch/tap m :keep-open))
            (close! src)
            (await (go (<! a)))
            (list (get (chan-info a) :closed?) (get (chan-info b) :closed?))"));
    }

    [Fact]
    public async Task An_existing_channel_can_be_a_tap()
    {
        Assert.Equal("(true 1)", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define mine (chan 2))
            (define t (ch/tap m mine))
            (await (chan-put src 1))
            (await (go (list (equals t mine) (<! mine))))"));
    }

    [Fact]
    public async Task An_item_whose_only_subscribers_have_closed_is_dropped_and_not_sent_to_other()
    {
        Assert.Equal("1", await Run(@"
            (define src (chan))
            (define p (ch/pub identity src))
            (define a (ch/sub p :a))
            (define other (ch/sub p :other :buffer 4))
            (close! a)
            (await (chan-put src :a))
            (await (chan-put src :b))
            (ch/dropped p)"));
    }

    [Fact]
    public async Task A_mult_node_run_with_a_full_source_loses_no_first_items()
    {
        Assert.Equal("((1 2) (1 2))", await Run(@"
            (define src (chan 2))
            (offer! src 1)
            (offer! src 2)
            (define a (chan 2))
            (define b (chan 2))
            ((get (flow/stage :mult) :run) (flow/mult) src (vector a b))
            (await (go (list (list (<! a) (<! a)) (list (<! b) (<! b)))))"));
    }

    [Fact]
    public async Task A_channel_given_as_a_tap_cannot_also_be_given_a_buffer()
    {
        await Fails<System.ArgumentException>("(ch/tap (ch/mult (chan)) (chan) :overflow :slide)");
        await Fails<System.ArgumentException>("(ch/sub (ch/pub identity (chan)) :a (chan) :buffer 2)");
    }

    [Fact]
    public async Task Taps_and_subscriptions_must_go_to_the_right_kind()
    {
        await Fails<System.ArgumentException>("(ch/sub (ch/mult (chan)) :x)");
        await Fails<System.ArgumentException>("(ch/tap (ch/pub identity (chan)))");
        await Fails<System.ArgumentException>("(ch/sub 42 :a)");
    }

    [Fact]
    public async Task A_source_error_closes_every_tap_with_it()
    {
        Assert.Equal("(\"boom\" \"boom\")", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define a (ch/tap m :buffer 1))
            (define b (ch/tap m :buffer 1))
            (close! src (new System.InvalidOperationException ""boom""))
            (define (fail-message ch) (try (<! ch) (catch System.Exception e (.Message e))))
            (define-async (msg ch) (try (await (chan-take ch)) (catch System.Exception e (.Message e))))
            (list (await (msg a)) (await (msg b)))"));
    }

    [Fact]
    public async Task A_tap_of_a_finished_mult_is_closed()
    {
        Assert.Equal("true", await Run(@"
            (define src (chan))
            (define m (ch/mult src))
            (define probe (ch/tap m))
            (close! src)
            (await (go (<! probe)))
            (get (chan-info (ch/tap m)) :closed?)"));
    }

    [Fact]
    public async Task Many_items_reach_many_taps()
    {
        Assert.Equal("(2000 2000 2000 2000)", await Run(AwaitAll + Drain + @"
            (define src (chan))
            (define m (ch/mult src))
            (define readers (apply vector (map (lambda (_) (drain (ch/tap m :buffer 3))) (range 4))))
            (onto-chan! src (range 2000))
            (map count (await (await-all readers)))"));
    }

    // ---- pub

    [Fact]
    public async Task A_pub_routes_by_topic_to_several_subscribers()
    {
        Assert.Equal("((1 3) (1 3) (2))", await Run(AwaitAll + Drain + @"
            (define src (chan))
            (define p (ch/pub (lambda (x) (if (odd? x) :odd :even)) src))
            (define rs (apply vector (map drain (list (ch/sub p :odd) (ch/sub p :odd) (ch/sub p :even)))))
            (onto-chan! src '(1 2 3))
            (await (await-all rs))"));
    }

    [Fact]
    public async Task A_pub_drops_items_nobody_subscribed_to_and_counts_them()
    {
        Assert.Equal("(1 (3))", await Run(Drain + @"
            (define src (chan))
            (define p (ch/pub (lambda (x) (if (> x 2) :big :small)) src))
            (define big (ch/sub p :big))
            (define r (drain big))
            (onto-chan! src '(1 3))
            (define got (await r))
            (list (ch/dropped p) got)"));
    }

    [Fact]
    public async Task Other_receives_what_no_topic_wants()
    {
        Assert.Equal("(9)", await Run(Drain + @"
            (define src (chan))
            (define p (ch/pub (lambda (x) :x) src))
            (define other (ch/sub p :other))
            (define r (drain other))
            (onto-chan! src '(9))
            (await r)"));
    }

    [Fact]
    public async Task Unsub_stops_a_subscription()
    {
        Assert.Equal("1", await Run(@"
            (define src (chan))
            (define p (ch/pub identity src))
            (define s (ch/sub p :a :buffer 4))
            (define probe (ch/sub p :a))
            (await (chan-put src :a))
            (await (go (<! probe)))
            (ch/unsub p :a s)
            (await (chan-put src :a))
            (await (go (<! probe)))
            (get (chan-info s) :count)"));
    }

    [Fact]
    public async Task Unsub_all_clears_one_topic_or_all_topics()
    {
        Assert.Equal("(0 0 true true)", await Run(@"
            (define src (chan))
            (define p (ch/pub identity src))
            (define a (ch/sub p :a :buffer 4))
            (define b (ch/sub p :b :buffer 4))
            (ch/unsub-all p :a)
            (await (chan-put src :a))
            (await (chan-put src :a))
            (define after-topic (ch/dropped p))
            (ch/unsub-all p)
            (await (chan-put src :b))
            (await (chan-put src :b))
            (await (chan-put src :b))
            (list (get (chan-info a) :count) (get (chan-info b) :count) (>= after-topic 1) (>= (ch/dropped p) 3))"));
    }

    [Fact]
    public async Task The_buffer_fn_sizes_the_channels_a_topic_makes()
    {
        Assert.Equal("(3 0)", await Run(@"
            (define p (ch/pub identity :buffer-fn (lambda (topic) (if (equals topic :fat) 3 0)) (chan)))
            (list (get (chan-info (ch/sub p :fat)) :capacity) (get (chan-info (ch/sub p :thin)) :capacity))"));
    }

    [Fact]
    public async Task Closing_the_source_closes_subscriptions_and_passes_the_error_on()
    {
        Assert.Equal("(true \"bad\")", await Run(@"
            (define src (chan))
            (define p (ch/pub identity src))
            (define a (ch/sub p :a))
            (define b (ch/sub p :b :keep-open))
            (close! src (new System.InvalidOperationException ""bad""))
            (define-async (msg ch) (try (await (chan-take ch)) (catch System.Exception e (.Message e))))
            (define m (await (msg a)))
            (list (not (get (chan-info b) :closed?)) m)"));
    }

    private async Task<TException> Fails<TException>(string source) where TException : Exception
    {
        var thrown = await Assert.ThrowsAsync<EvalException>(() => Run(source));
        return Assert.IsAssignableFrom<TException>(thrown.InnerException ?? thrown);
    }

    [Fact]
    public async Task A_pub_node_with_ports_refuses_other_topics()
    {
        await Fails<System.ArgumentException>(@"
            ((get (flow/stage :pub) :run) (flow/pub identity :ports #(:a)) (chan) {:b (vector (chan))})");
    }

    [Fact]
    public async Task A_failing_key_fn_closes_the_source_and_passes_the_error_on()
    {
        Assert.Equal("(true \"nope\")", await Run(@"
            (define src (chan))
            (define p (ch/pub (lambda (x) (if (equals x 2) (throw (new System.InvalidOperationException ""nope"")) :a)) src))
            (define s (ch/sub p :a :buffer 4))
            (define-async (msg ch) (try (let (x (await (chan-take ch))) (if (nil? x) nil (await (chan-take ch)))) (catch System.Exception e (.Message e))))
            (await (chan-put src 1))
            (await (chan-put src 2))
            (define m (await (msg s)))
            (list (get (chan-info src) :closed?) m)"));
    }

    [Fact]
    public async Task An_unknown_option_is_an_error()
    {
        await Fails<System.ArgumentException>("(ch/tap (ch/mult (chan)) :bufer 3)");
        await Fails<System.ArgumentException>("(ch/pub identity :buffr 3 (chan))");
    }

    // ---- the stage table

    [Fact]
    public async Task The_stage_table_runs_mult_and_pub_from_graph_nodes()
    {
        Assert.Equal("(true true)", await Run(@"
            (list (not (nil? (get (flow/stage :mult) :run))) (not (nil? (get (flow/stage :pub) :run))))"));
    }

    [Fact]
    public async Task Running_a_mult_node_feeds_the_given_channels()
    {
        Assert.Equal("(1 1)", await Run(@"
            (define src (chan))
            (define a (chan 2))
            (define b (chan 2))
            ((get (flow/stage :mult) :run) (flow/mult) src (vector a b))
            (await (chan-put src 1))
            (await (go (list (<! a) (<! b))))"));
    }

    [Fact]
    public async Task Running_a_pub_node_feeds_the_channels_of_each_topic()
    {
        Assert.Equal("(:x :x)", await Run(@"
            (define src (chan))
            (define a (chan 2))
            (define b (chan 2))
            ((get (flow/stage :pub) :run) (flow/pub identity) src {:x (vector a b)})
            (await (chan-put src :x))
            (await (go (list (<! a) (<! b))))"));
    }
}
