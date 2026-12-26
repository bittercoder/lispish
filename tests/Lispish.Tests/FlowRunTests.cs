#pragma warning disable xUnit1051 // These tests bound their waits with their own time limit.
using System.Threading.Channels;
using Lispish;

namespace Lispish.Tests;

/// <summary>Running a flow: flow/start and the lifecycle, the policies, backpressure, and the counters that inspect reads.</summary>
[Collection(RunsAloneCollection.Name)]
public class FlowRunTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 2 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private async Task<string> Run(string source) => (await _evaluator.EvalAllAsync(source).WaitAsync(Limit)).ToSyntax();

    // Drains a closed channel into a vector, and waits for a flow, as the tests need them.
    private const string Helpers = """
        (define-async (items ch) (await (ch/into #() ch)))
        (define (sorted xs) (apply vector (sort < xs)))
        (define (kinds-of fl) (map (lambda (e) (get e :from)) (flow/%edge-stats fl)))
        (define-async (settle! pred) (while (not (pred)) (<! (timeout 2))))
        """;

    private Task<string> Go(string body) => Run(Helpers + body);

    // ---- end to end

    [Fact]
    public async Task A_linear_pipeline_runs_to_completion()
    {
        Assert.Equal("(:completed #(2 4 6 8 10))", await Go("""
            (define out (chan 10))
            (define g (flow lin
              (src (flow/source (list 1 2 3 4 5)))
              (dbl (flow/map (lambda (x) (* x 2))) :in src)
              (snk (flow/sink out) :in dbl)))
            (define fl (flow/start g))
            (define status (await (flow/wait fl)))
            (close! out)
            (list status (await (items out)))
            """));
    }

    // A vector or set can be called, but as a source it is still the items to feed.
    [Theory]
    [InlineData("#(1 2 3)")]
    [InlineData("(set 1 2 3)")]
    public async Task A_source_of_a_vector_or_set_feeds_its_items(string items)
    {
        Assert.Equal("#(1 2 3)", await Go($$"""
            (define out (chan 10))
            (define g (flow lin
              (src (flow/source {{items}}))
              (snk (flow/sink out) :in src)))
            (await (flow/run g))
            (close! out)
            (sorted (await (items out)))
            """));
    }

    [Fact]
    public async Task A_running_flow_is_a_map_that_names_its_graph()
    {
        Assert.Equal("(:running-flow lin nightly true)", await Go("""
            (define g (flow lin
              (src (flow/source (list 1)))
              (snk (flow/sink (lambda (x) x)) :in src)))
            (define fl (flow/start g :name 'nightly))
            (await (flow/wait fl))
            (list (get fl :kind) (get (get fl :graph) :name) (get fl :name) (= (get fl :graph) g))
            """));
    }

    [Fact]
    public async Task flow_run_starts_waits_and_gives_the_result()
    {
        Assert.Equal("(15 {})", await Go("""
            (define total (atom 0))
            (define g (flow sum
              (src (flow/source (list 1 2 3 4 5)))
              (snk (flow/sink (lambda (x) (swap! total + x))) :in src)))
            (define r (await (flow/run g)))
            (list (deref total) r)
            """));
    }

    [Fact]
    public async Task A_split_and_a_merge_route_every_item_once()
    {
        Assert.Equal("#(1 2 3 4 5 6)", await Go("""
            (define out (chan 10))
            (define g (flow sm
              (src (flow/source (list 1 2 3 4 5 6)))
              (route (flow/split (lambda (x) (if (even? x) :even :odd)) :ports #(:even :odd)) :in src)
              (twice (flow/map (lambda (x) x)) :in #(route :even))
              (all (flow/merge) :in twice #(route :odd))
              (snk (flow/sink out) :in all)))
            (await (flow/run g))
            (close! out)
            (sorted (await (items out)))
            """));
    }

    [Fact]
    public async Task A_split_keeps_going_when_one_output_is_closed_and_counts_what_it_drops()
    {
        Assert.Equal("(:completed 25 true true)", await Go("""
            (define evens (chan))
            (close! evens)
            (define odds (atom 0))
            (define g (flow sc
              (src (flow/source (apply list (range 50))))
              (route (flow/split (lambda (x) (if (even? x) :even :odd)) :ports #(:even :odd)) :in src)
              (se (flow/sink evens) :in #(route :even))
              (so (flow/sink (lambda (x) (swap! odds inc))) :in #(route :odd))))
            (define fl (flow/start g))
            (define status (await (flow/wait fl)))
            (define route (get (flow/%node-stats fl) 'route))
            (define edge (first (filter (lambda (e) (= (get e :to) 'se)) (flow/%edge-stats fl))))
            (list status (deref odds) (> (get route :dropped) 0) (= (get route :dropped) (get edge :dropped)))
            """));
    }

    [Fact]
    public async Task A_mult_gives_every_item_to_every_consumer()
    {
        Assert.Equal("(#(1 2 3) #(10 20 30))", await Go("""
            (define a (chan 10))
            (define b (chan 10))
            (define g (flow mu
              (src (flow/source (list 1 2 3)))
              (m (flow/mult) :in src)
              (ten (flow/map (lambda (x) (* x 10))) :in m)
              (sa (flow/sink a) :in m)
              (sb (flow/sink b) :in ten)))
            (await (flow/run g))
            (close! a) (close! b)
            (list (await (items a)) (await (items b)))
            """));
    }

    [Fact]
    public async Task A_pub_sends_each_item_to_its_topic_and_the_rest_to_other()
    {
        Assert.Equal("(#(2 4) #(1 3) #(5))", await Go("""
            (define evens (chan 10))
            (define odds (chan 10))
            (define rest-of (chan 10))
            (define g (flow pb
              (src (flow/source (list 1 2 3 4 5)))
              (p (flow/pub (lambda (x) (cond (> x 4) :big (even? x) :even :else :odd))) :in src)
              (se (flow/sink evens) :in #(p :even))
              (so (flow/sink odds) :in #(p :odd))
              (sr (flow/sink rest-of) :in #(p :other))))
            (await (flow/run g))
            (close! evens) (close! odds) (close! rest-of)
            (list (await (items evens)) (await (items odds)) (await (items rest-of)))
            """));
    }

    [Fact]
    public async Task A_subflow_runs_inside_the_flow_that_holds_it()
    {
        Assert.Equal("#(3 5 7)", await Go("""
            (define out (chan 10))
            (define inner (flow inner
              (:inputs {:in a})
              (:outputs {:out b})
              (a (flow/map (lambda (x) (* x 2))))
              (b (flow/map inc) :in a)))
            (define g (flow outer
              (src (flow/source (list 1 2 3)))
              (sub (flow/subflow inner) :in src)
              (snk (flow/sink out) :in sub)))
            (await (flow/run g))
            (close! out)
            (await (items out))
            """));
    }

    [Fact]
    public async Task The_node_ids_of_a_subflow_are_prefixed_in_the_stats()
    {
        Assert.Equal("(sub/a sub/b)", await Go("""
            (define inner (flow inner
              (:inputs {:in a})
              (:outputs {:out b})
              (a (flow/map inc))
              (b (flow/map inc) :in a)))
            (define g (flow outer
              (src (flow/source (list 1)))
              (sub (flow/subflow inner) :in src)
              (snk (flow/sink (lambda (x) x)) :in sub)))
            (define fl (flow/start g))
            (await (flow/wait fl))
            (%flow-by-text (filter (lambda (k) (.StartsWith (str k) "sub/")) (keys (flow/%node-stats fl))))
            """));
    }

    [Fact]
    public async Task An_empty_source_completes_without_a_deadlock()
    {
        Assert.Equal(":completed", await Go("""
            (define g (flow empty
              (src (flow/source '()))
              (m (flow/map inc) :in src)
              (snk (flow/sink (lambda (x) x)) :in m)))
            (await (flow/wait (flow/start g)))
            """));
    }

    [Fact]
    public async Task Ten_thousand_items_arrive_in_order_through_parallel_stages()
    {
        Assert.Equal("(:completed 10000 true)", await Go("""
            (define out (chan 100))
            (define g (flow big
              (src (flow/source (range 10000)))
              (a (flow/map inc :parallel 4) :in src)
              (b (flow/filter (lambda (x) true) :parallel 3) :in a)
              (snk (flow/sink out :close-sink true) :in b)))
            (define fl (flow/start g))
            (define got (items out))
            (define status (await (flow/wait fl)))
            (define xs (await got))
            (list status (count xs) (= xs (apply vector (range 1 10001))))
            """));
    }

    // ---- source kinds

    private const string GraphOf = """
        (define (graph-of source out & opts)
          (flow/append-node (flow/append-node (flow/graph 'k) 'src (flow/node (apply flow/source source opts) '()))
                            'snk (flow/node (flow/sink out) '(src))))
        """;

    [Fact]
    public async Task A_source_can_be_a_channel_a_sequence_or_a_function()
    {
        Assert.Equal("(#(1 2 3) #(4 5) #(0 1 2))", await Go(GraphOf + """
            (define n (atom -1))
            (define (next) (let (v (swap! n inc)) (if (< v 3) v nil)))
            (define a (chan 10)) (define b (chan 10)) (define c (chan 10))
            (await (flow/run (graph-of (to-chan '(1 2 3)) a)))
            (await (flow/run (graph-of '(4 5) b)))
            (await (flow/run (graph-of next c)))
            (close! a) (close! b) (close! c)
            (list (await (items a)) (await (items b)) (await (items c)))
            """));
    }

    [Fact]
    public async Task A_lazy_sequence_is_pulled_only_as_fast_as_the_flow_takes_it()
    {
        Assert.Equal("((0 1 2) true :stopped)", await Go(GraphOf + """
            (define out (chan 10))
            (define g (flow/append-node (flow/append-node (flow/append-node (flow/graph 'k)
                  'src (flow/node (flow/source (range 1000000)) '()))
                  'few (flow/node (flow/map identity) '(src)))
                  'snk (flow/node (flow/sink out) '(few))))
            (define fl (flow/start g))
            (define got (atom #()))
            (define-async (take-3) (let (xs (atom '())) (dotimes (i 3) (let (v (<! out)) (swap! xs (lambda (l) (append l (list v)))))) (deref xs)))
            (define three (await (take-3)))
            (define pulled (get (get (flow/%node-stats fl) 'src) :in))
            (list three (< pulled 100) (await (flow/stop fl)))
            """));
    }

    [Fact]
    public async Task A_caller_channel_is_left_open_unless_close_source_is_set()
    {
        Assert.Equal("(false true)", await Go(GraphOf + """
            (define-async (ends-with options)
              (let (src (chan 5) fl (flow/start (apply graph-of src (chan 10) options)))
                (offer! src 1)
                (await (flow/drain fl))
                (get (chan-info src) :closed?)))
            (list (await (ends-with '())) (await (ends-with '(:close-source true))))
            """));
    }

    [Fact]
    public async Task A_channel_reader_and_an_async_sequence_are_sources()
    {
        var channel = Channel.CreateUnbounded<object>();
        for (var i = 1; i <= 3; i++) channel.Writer.TryWrite((long)i);
        channel.Writer.Complete();
        _evaluator.Define("a-reader", _ => new DotNetObject(channel.Reader));
        _evaluator.Define("a-seq", _ => new DotNetObject(Numbers(3)));
        Assert.Equal("(#(1 2 3) #(1 2 3))", await Go(GraphOf + """
            (define a (chan 10)) (define b (chan 10))
            (await (flow/run (graph-of (a-reader) a)))
            (await (flow/run (graph-of (a-seq) b)))
            (close! a) (close! b)
            (list (await (items a)) (await (items b)))
            """));
    }

    // ---- failures and policies

    private const string Boom = """
        (define (boom-on-two x) (if (= x 2) (raise-error "boom") x))
        """;

    [Fact]
    public async Task A_failing_stage_fails_the_flow_and_the_error_reaches_result()
    {
        Assert.Equal("(:failed m 2 1 true)", await Go(Boom + """
            (define g (flow bad
              (src (flow/source (list 1 2 3)))
              (m (flow/map boom-on-two) :in src)
              (snk (flow/sink (chan 10)) :in m)))
            (define fl (flow/start g))
            (define status (await (flow/wait fl)))
            (define err (try (await (flow/result fl)) (catch FlowFailed e e)))
            (list status (.Node err) (.Item err) (.Attempts err) (and (= err (flow/error fl)) (= (%flow-count (flow/errors fl)) 1)))
            """));
    }

    [Fact]
    public async Task A_failure_closes_every_edge_with_the_error()
    {
        Assert.Equal("(true true)", await Go(Boom + """
            (define g (flow bad
              (src (flow/source (list 1 2 3)))
              (m (flow/map boom-on-two) :in src)
              (snk (flow/sink (chan 10)) :in m)))
            (define fl (flow/start g))
            (await (flow/wait fl))
            (define edges (flow/%edge-stats fl))
            (list (every? (lambda (e) (get e :closed)) edges) (every? (lambda (e) (and (= 0 (get e :pending-puts)) (= 0 (get e :pending-takes)))) edges))
            """));
    }

    [Fact]
    public async Task A_failed_flow_reports_failed_state_and_the_last_error_of_the_node()
    {
        Assert.Equal("(:failed 1 true 2)", await Go(Boom + """
            (define g (flow bad
              (src (flow/source (list 1 2 3)))
              (m (flow/map boom-on-two) :in src)
              (snk (flow/sink (chan 10)) :in m)))
            (define fl (flow/start g))
            (await (flow/wait fl))
            (define stats (get (flow/%node-stats fl) 'm))
            (list (get stats :state) (get stats :errors) (.StartsWith (get (get stats :last-error) :message) "boom") (get (get stats :last-error) :item))
            """));
    }

    [Fact]
    public async Task The_skip_policy_drops_the_item_and_counts_the_error()
    {
        Assert.Equal("(:completed #(1 3) 1 1)", await Go(Boom + """
            (define out (chan 10))
            (define g (flow sk
              (defaults :on-error :skip)
              (src (flow/source (list 1 2 3)))
              (m (flow/map boom-on-two) :in src)
              (snk (flow/sink out :close-sink true) :in m)))
            (define fl (flow/start g))
            (define status (await (flow/wait fl)))
            (define stats (get (flow/%node-stats fl) 'm))
            (list status (await (items out)) (get stats :errors) (get stats :dropped))
            """));
    }

    [Fact]
    public async Task Retry_runs_a_failing_call_again_until_it_works()
    {
        Assert.Equal("(:completed #(10 20) 2 3)", await Go("""
            (define calls (atom 0))
            (define (flaky x)
              (if (and (= x 1) (< (swap! calls inc) 3)) (raise-error "not yet") (* x 10)))
            (define out (chan 10))
            (define g (flow rt
              (src (flow/source (list 1 2)))
              (m (flow/map flaky) :in src)
              (on-error m :retry 3)
              (snk (flow/sink out :close-sink true) :in m)))
            (define fl (flow/start g))
            (define status (await (flow/wait fl)))
            (list status (await (items out)) (get (get (flow/%node-stats fl) 'm) :errors) (deref calls))
            """));
    }

    [Fact]
    public async Task A_failure_after_the_retries_are_used_up_fails_the_flow_with_the_attempts()
    {
        Assert.Equal("(:failed 3)", await Go("""
            (define g (flow rt
              (src (flow/source (list 1)))
              (m (flow/map (lambda (x) (raise-error "always"))) :in src)
              (on-error m :retry 2)
              (snk (flow/sink (chan 10)) :in m)))
            (define fl (flow/start g))
            (list (await (flow/wait fl)) (.Attempts (flow/error fl)))
            """));
    }

    [Fact]
    public async Task Dead_letter_sends_the_item_and_the_error_to_a_channel()
    {
        Assert.Equal("(:completed #(1 3) (m 2 true))", await Go(Boom + """
            (define out (chan 10))
            (define dead (chan 10))
            (define g (flow dl
              (defaults :on-error :dead-letter :dead-letter dead)
              (src (flow/source (list 1 2 3)))
              (m (flow/map boom-on-two) :in src)
              (snk (flow/sink out :close-sink true) :in m)))
            (define status (await (flow/wait (flow/start g))))
            (define letter (poll! dead))
            (list status (await (items out)) (list (get letter :node) (get letter :value) (.StartsWith (.Message (get letter :error)) "boom")))
            """));
    }

    [Fact]
    public async Task Dead_letter_can_name_a_sink_of_the_flow()
    {
        Assert.Equal("(:completed 1 m)", await Go(Boom + """
            (define out (chan 10))
            (define dead (chan 10))
            (define g (flow dl
              (defaults :on-error :dead-letter :dead-letter dlq)
              (src (flow/source (list 1 2 3)))
              (m (flow/map boom-on-two) :in src)
              (snk (flow/sink out :close-sink true) :in m)
              (none (flow/source '()))
              (dlq (flow/sink dead :close-sink true) :in none)))
            (define status (await (flow/wait (flow/start g))))
            (define letters (await (items dead)))
            (list status (count letters) (get (first letters) :node))
            """));
    }

    [Fact]
    public async Task A_policy_of_the_graph_applies_to_the_nodes_it_matches()
    {
        Assert.Equal("(:completed #(1 3))", await Go(Boom + """
            (define out (chan 10))
            (define g (flow/add-policy
                        (flow pol
                          (src (flow/source (list 1 2 3)))
                          (m (flow/map boom-on-two) :in src)
                          (snk (flow/sink out :close-sink true) :in m))
                        :map :then :skip))
            (define status (await (flow/wait (flow/start g))))
            (list status (await (items out)))
            """));
    }

    [Fact]
    public async Task A_sink_that_fails_fails_the_flow_and_stops_the_work_upstream()
    {
        Assert.Equal("(:failed snk true)", await Go("""
            (define g (flow sf
              (src (flow/source (range 100000)))
              (snk (flow/sink (lambda (x) (if (= x 3) (raise-error "no more") x))) :in src)))
            (define fl (flow/start g))
            (define status (await (flow/wait fl)))
            (list status (.Node (flow/error fl)) (< (get (get (flow/%node-stats fl) 'src) :in) 100))
            """));
    }

    [Fact]
    public async Task A_source_function_that_fails_fails_the_flow()
    {
        Assert.Equal("(:failed src)", await Go("""
            (define g (flow sf
              (src (flow/source (lambda () (raise-error "source down"))))
              (snk (flow/sink identity) :in src)))
            (define fl (flow/start g))
            (list (await (flow/wait fl)) (.Node (flow/error fl)))
            """));
    }

    [Fact]
    public async Task A_split_that_names_no_port_fails_by_the_policy_of_the_node()
    {
        Assert.Equal("(:failed route)", await Go("""
            (define g (flow sp
              (src (flow/source (list 1)))
              (route (flow/split (lambda (x) :nowhere) :ports #(:a :b)) :in src)
              (sa (flow/sink identity) :in #(route :a))
              (sb (flow/sink identity) :in #(route :b))))
            (define fl (flow/start g))
            (list (await (flow/wait fl)) (.Node (flow/error fl)))
            """));
    }

    [Fact]
    public async Task An_edge_buffer_sizes_the_channel_of_that_edge()
    {
        Assert.Equal("(10 3)", await Go("""
            (define g (flow eb
              (defaults :buffer 3)
              (src (flow/source (list 1)))
              (m (flow/map inc) :in (src :buffer 10))
              (snk (flow/sink identity) :in m)))
            (define fl (flow/start g))
            (await (flow/wait fl))
            (define edges (flow/%edge-stats fl))
            (list (get (first edges) :cap) (get (nth 1 edges) :cap))
            """));
    }

    [Fact]
    public async Task Drop_if_skips_items_before_the_operation()
    {
        Assert.Equal("(:completed #(2 4))", await Go("""
            (define out (chan 10))
            (define g (flow di
              (src (flow/source (list 1 2 3 4)))
              (m (flow/map identity :drop-if odd?) :in src)
              (snk (flow/sink out :close-sink true) :in m)))
            (list (await (flow/wait (flow/start g))) (await (items out)))
            """));
    }

    [Fact]
    public async Task A_parallel_stage_that_is_not_ordered_still_gives_every_item()
    {
        Assert.Equal("#(0 1 2 3 4 5 6 7 8 9)", await Go("""
            (define out (chan 20))
            (define g (flow up
              (src (flow/source (range 10)))
              (m (flow/map identity :parallel 4 :ordered false) :in src)
              (snk (flow/sink out :close-sink true) :in m)))
            (await (flow/run g))
            (sorted (await (items out)))
            """));
    }

    [Fact]
    public async Task A_cancellation_raised_by_a_node_is_an_error_of_the_node()
    {
        Assert.Equal("(:failed 2 2)", await Go("""
            (define g (flow tc
              (src (flow/source (list 1)))
              (m (flow/map (lambda (x) (throw (new System.Threading.Tasks.TaskCanceledException "timed out")))) :in src)
              (on-error m :retry 1)
              (snk (flow/sink (chan 10)) :in m)))
            (define fl (flow/start g))
            (define status (await (flow/wait fl)))
            (list status (.Attempts (flow/error fl)) (get (get (flow/%node-stats fl) 'm) :errors))
            """));
    }

    [Fact]
    public async Task A_map_whose_function_is_not_callable_fails_the_flow()
    {
        Assert.Equal(":failed", await Go("""
            (define g (flow/append-node (flow/append-node (flow/append-node (flow/graph 'x)
                'src (flow/node (flow/source '(1)) '()))
                'm (flow/node (flow/map 5) '(src)))
                's (flow/node (flow/sink identity) '(m))))
            (await (flow/wait (flow/start g)))
            """));
    }

    [Fact]
    public async Task A_dead_letter_sink_that_is_the_only_sink_still_ends()
    {
        Assert.Equal(":completed", await Go("""
            (define g (flow dd
              (defaults :dead-letter dlq)
              (src (flow/source (list 1 2)))
              (dlq (flow/sink (chan 10)) :in src)))
            (await (flow/wait (flow/start g)))
            """));
    }

    [Fact]
    public async Task A_flow_that_fails_to_start_stops_the_nodes_it_had_started()
    {
        Assert.Equal("(true false)", await Go("""
            (flow/stage-run! :filter (lambda (& args) (raise-error "cannot start")))
            (define in (chan 5))
            (define g (flow fs
              (src (flow/source in))
              (f (flow/filter identity) :in src)
              (snk (flow/sink identity) :in f)))
            (define refused (try (flow/start g) false (catch System.Exception e true)))
            (await (settle! (lambda () (zero? (get (chan-info in) :pending-takes)))))
            (list refused (> (get (chan-info in) :pending-takes) 0))
            """));
    }

    [Fact]
    public async Task Pausing_a_flow_that_was_stopped_does_not_hold_it_up()
    {
        Assert.Equal("(true :stopped)", await Go("""
            (define in (chan))
            (define fl (flow/start (flow ps (src (flow/source in)) (m (flow/map identity) :in src) (snk (flow/sink identity) :in m))))
            (define stopping (flow/stop fl))
            (define paused (await (flow/pause fl)))
            (list (not (= paused :paused)) (await stopping))
            """));
    }

    [Fact]
    public async Task Stop_and_failure_leave_the_channels_the_caller_gave_open()
    {
        Assert.Equal("(:stopped false false :failed false)", await Go(Boom + """
            (define-async (run-with finish)
              (let (in (chan 5) out (chan 5)
                    fl (flow/start (flow cl (src (flow/source in :close-source true))
                                            (m (flow/map boom-on-two) :in src)
                                            (snk (flow/sink out :close-sink true) :in m))))
                (finish fl in)
                (let (status (await (flow/wait fl)))
                  (list status (get (chan-info in) :closed?) (get (chan-info out) :closed?)))))
            (define stopped (await (run-with (lambda (fl in) (flow/stop fl)))))
            (define failed (await (run-with (lambda (fl in) (offer! in 1) (offer! in 2)))))
            (list (first stopped) (second stopped) (nth 2 stopped) (first failed) (nth 2 failed))
            """));
    }

    [Fact]
    public async Task Pause_holds_back_a_retry_too()
    {
        Assert.Equal("(:paused 1)", await Go("""
            (define calls (atom 0))
            (define g (flow pr
              (src (flow/source (list 1)))
              (m (flow/map (lambda (x) (swap! calls inc) (raise-error "no"))) :in src)
              (on-error m :retry 50 :backoff 5)
              (snk (flow/sink identity) :in m)))
            (define fl (flow/start g))
            (await (settle! (lambda () (> (deref calls) 0))))
            (define paused (await (flow/pause fl)))
            (await (chan-take (timeout 50)))
            (define before (deref calls))
            (await (chan-take (timeout 50)))
            (list paused (if (= before (deref calls)) 1 0))
            """));
    }

    [Fact]
    public async Task A_sink_function_under_skip_is_not_reported_as_a_failure()
    {
        Assert.Equal("(:completed 0 1)", await Go(Boom + """
            (define fl (flow/start (flow ss
              (src (flow/source (list 1 2 3)))
              (snk (flow/sink boom-on-two :on-error :skip) :in src))))
            (list (await (flow/wait fl)) (%flow-count (flow/errors fl)) (get (get (flow/%node-stats fl) 'snk) :errors))
            """));
    }

    [Fact]
    public async Task A_graph_that_ends_in_no_sink_is_refused()
    {
        Assert.Equal("true", await Go("""
            (define g (flow/append-node (flow/append-node (flow/graph 'x) 'src (flow/node (flow/source '(1)) '())) 'm (flow/node (flow/map inc) '(src))))
            (try (flow/start g) false (catch FlowInvalid e true))
            """));
    }

    [Fact]
    public async Task An_unknown_start_option_is_refused()
    {
        Assert.Equal("true", await Go("""
            (define g (flow o (src (flow/source '(1))) (snk (flow/sink identity) :in src)))
            (try (flow/start g :nmae "x") false (catch System.Exception e true))
            """));
    }

    [Fact]
    public async Task Stop_ends_a_flow_in_flight_and_leaves_no_pending_operations()
    {
        Assert.Equal("(:stopped true true false)", await Go("""
            (define n (atom 0))
            (define out (chan 1))
            (define g (flow endless
              (defaults :buffer 2)
              (src (flow/source (lambda () (swap! n inc))))
              (m (flow/map (lambda (x) x) :parallel 3) :in src)
              (snk (flow/sink out) :in m)))
            (define fl (flow/start g))
            (await (settle! (lambda () (some (lambda (e) (> (get e :pending-puts) 0)) (flow/%edge-stats fl)))))
            (define status (await (flow/stop fl)))
            (define edges (flow/%edge-stats fl))
            (list status
                  (every? (lambda (e) (get e :closed)) edges)
                  (every? (lambda (e) (and (= 0 (get e :pending-puts)) (= 0 (get e :pending-takes)))) edges)
                  (get (chan-info out) :closed?))
            """));
    }

    [Fact]
    public async Task Stop_gives_up_a_call_that_is_still_running()
    {
        Assert.Equal(":stopped", await Go("""
            (define never (chan))
            (define g (flow hung
              (src (flow/source (list 1)))
              (m (flow/map (async-lambda (x) (<! never) x)) :in src)
              (snk (flow/sink (chan 10)) :in m)))
            (define fl (flow/start g))
            (await (settle! (lambda () (= 1 (first (get (get (flow/%node-stats fl) 'm) :workers))))))
            (await (flow/stop fl))
            """));
    }

    [Fact]
    public async Task Drain_closes_the_sources_and_lets_what_is_in_flight_out()
    {
        Assert.Equal("(:completed #(2 3 4) false)", await Go("""
            (define in (chan 10))
            (define out (chan 10))
            (define g (flow dr
              (src (flow/source in))
              (m (flow/map inc) :in src)
              (snk (flow/sink out :close-sink true) :in m)))
            (define fl (flow/start g))
            (offer! in 1) (offer! in 2) (offer! in 3)
            (await (settle! (lambda () (and (zero? (get (chan-info in) :count)) (= 3 (get (get (flow/%node-stats fl) 'src) :in))))))
            (define status (await (flow/drain fl)))
            (list status (await (items out)) (get (chan-info in) :closed?))
            """));
    }

    [Fact]
    public async Task Pause_holds_back_new_work_until_resume()
    {
        Assert.Equal("(:paused nil :running #(1 2 3) :completed)", await Go("""
            (define in (chan 10))
            (define out (chan 10))
            (define g (flow pa
              (src (flow/source in))
              (m (flow/map identity) :in src)
              (snk (flow/sink out :close-sink true) :in m)))
            (define fl (flow/start g))
            (define paused (await (flow/pause fl)))
            (offer! in 1) (offer! in 2) (offer! in 3)
            (await (settle! (lambda () (< (get (chan-info in) :count) 3))))
            (define held (poll! out))
            (define resumed (await (flow/resume fl)))
            (close! in)
            (define status (await (flow/wait fl)))
            (list paused held resumed (await (items out)) status)
            """));
    }

    [Fact]
    public async Task Drain_resumes_a_paused_flow()
    {
        Assert.Equal("(:paused :completed #(1))", await Go("""
            (define in (chan 10))
            (define out (chan 10))
            (define g (flow pd
              (src (flow/source in))
              (snk (flow/sink out :close-sink true) :in src)))
            (define fl (flow/start g))
            (define paused (await (flow/pause fl)))
            (offer! in 1)
            (list paused (await (flow/drain fl)) (await (items out)))
            """));
    }

    [Fact]
    public async Task Waiting_on_a_finished_flow_gives_its_status_again()
    {
        Assert.Equal("(:completed :completed :completed :completed)", await Go("""
            (define fl (flow/start (flow w (src (flow/source '(1))) (snk (flow/sink identity) :in src))))
            (list (await (flow/wait fl)) (await (flow/wait fl)) (await (flow/stop fl)) (await (flow/drain fl)))
            """));
    }

    [Fact]
    public async Task The_status_of_a_running_flow_is_running_and_the_functions_refuse_other_values()
    {
        Assert.Equal("(:running true)", await Go("""
            (define in (chan))
            (define fl (flow/start (flow w (src (flow/source in)) (snk (flow/sink identity) :in src))))
            (define status (flow/status fl))
            (define refused (try (flow/status {}) false (catch System.Exception e true)))
            (flow/stop fl)
            (list status refused)
            """));
    }

    [Fact]
    public async Task A_graph_that_is_not_valid_does_not_start()
    {
        Assert.Equal("true", await Go("""
            (define bad (flow/append-node (flow/graph 'x) 'm (flow/node (flow/map inc) '(nope))))
            (try (flow/start bad) false (catch FlowInvalid e true))
            """));
    }

    // ---- backpressure

    [Fact]
    public async Task Small_buffers_hold_the_producer_back_from_a_slow_consumer()
    {
        Assert.Equal("(true true 1000)", await Go("""
            (define gate (promise-chan))
            (define seen (atom 0))
            (define g (flow bp
              (defaults :buffer 2)
              (src (flow/source (range 1000)))
              (m (flow/map inc) :in src)
              (snk (flow/sink (async-lambda (x) (<! gate) (swap! seen inc) nil)) :in m)))
            (define fl (flow/start g))
            (await (settle! (lambda () (some (lambda (e) (> (get e :pending-puts) 0)) (flow/%edge-stats fl)))))
            (await (settle! (lambda () (let (n (get (get (flow/%node-stats fl) 'src) :out)) (= n (get (get (flow/%node-stats fl) 'src) :out))))))
            (define pulled (get (get (flow/%node-stats fl) 'src) :in))
            (define within (every? (lambda (e) (<= (get e :depth) (get e :cap))) (flow/%edge-stats fl)))
            (close! gate)
            (await (flow/wait fl))
            (list (< pulled 20) within (deref seen))
            """));
    }

    private static async IAsyncEnumerable<long> Numbers(int count)
    {
        for (var i = 1; i <= count; i++)
        {
            await Task.Yield();
            yield return i;
        }
    }

    [Theory]
    [InlineData("(flow/mult)", "fan")]
    [InlineData("(flow/pub (lambda (x) :a))", "#(fan :a)")]
    public async Task A_flow_that_ends_stops_its_source_when_every_tap_or_subscriber_has_ended(string fan, string input)
    {
        Assert.Equal("(:completed true)", await Go($$"""
            (define out (chan 1))
            (close! out)
            (define pulls (atom 0))
            (define fl (flow/start (flow gone
              (src (flow/source (lambda () (swap! pulls inc))))
              (fan {{fan}} :in src)
              (snk (flow/sink out) :in {{input}}))))
            (define status (await (flow/wait fl)))
            (<! (timeout 50))
            (define before (deref pulls))
            (<! (timeout 50))
            (list status (= before (deref pulls)))
            """));
    }
}
