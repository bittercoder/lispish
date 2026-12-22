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

    private static async IAsyncEnumerable<long> Numbers(int count)
    {
        for (var i = 1; i <= count; i++)
        {
            await Task.Yield();
            yield return i;
        }
    }
}
