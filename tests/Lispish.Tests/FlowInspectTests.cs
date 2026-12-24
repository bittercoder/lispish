#pragma warning disable xUnit1051 // These tests bound their waits with their own time limit.
using Lispish;

namespace Lispish.Tests;

/// <summary>The live state of a running flow: inspect, why-stuck, subscribe, watch and the display of a running flow.</summary>
[Collection(RunsAloneCollection.Name)]
public class FlowInspectTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 2 };
    private readonly List<Display> _shown = [];

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private async Task<string> Run(string source) => (await _evaluator.EvalAllAsync(source).WaitAsync(Limit)).ToSyntax();

    // A flow of a channel source, a map and a sink that waits at a gate, so that its state can be held still.
    private const string Helpers = """
        (define-async (settle! pred) (while (not (pred)) (<! (timeout 2))))
        (define (node-state fl id) (get (get (flow/%node-stats fl) id) :state))
        (define now (atom 0))
        (reset! flow/%clock (lambda () (deref now)))
        (define gate (promise-chan))
        (define src (chan 100))
        (define seen (atom 0))
        (define g (flow gated
          (defaults :buffer 1)
          (in (flow/source src))
          (m (flow/map inc) :in in)
          (snk (flow/sink (async-lambda (x) (<! gate) (swap! seen inc) nil)) :in m)))
        """;

    private Task<string> Go(string body) => Run(Helpers + body);

    // Items put on the source, and a wait until the flow is holding them: the sink at its gate, the stages full behind it.
    private const string Jam = """
        (await (onto-chan! src (range 8) :keep-open))
        (await (settle! (lambda () (and (= :running (node-state fl 'snk)) (= :blocked-on-put (node-state fl 'm)) (= :blocked-on-put (node-state fl 'in))))))
        """;

    private async Task Until(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < Limit, "timed out");
            await Task.Delay(2);
        }
    }

    // ---- inspect

    [Fact]
    public async Task A_snapshot_has_the_documented_shape()
    {
        Assert.Equal("(:running gated true #(in m snk) #((in m) (m snk)) true true 3 (:in :out))", await Go("""
            (define fl (flow/start g))
            (define s (flow/inspect fl))
            (close! gate) (close! src)
            (await (flow/wait fl))
            (list (get s :status) (get s :name) (= (get s :graph) g)
                  (get s :order) (apply vector (map (lambda (e) (list (get e :from) (get e :to))) (get s :edges)))
                  (integer? (get s :at)) (vector? (get s :edges)) (count (get s :nodes))
                  (sort (lambda (a b) (equals a :in)) (keys (get (get (get s :nodes) 'm) :rate))))
            """));
    }

    [Fact]
    public async Task A_snapshot_of_a_flow_with_a_subflow_names_the_inner_nodes_and_is_drawn()
    {
        Assert.Equal("(true true true)", await Go("""
            (define inner (flow inner
              (:inputs {:in a})
              (:outputs {:out b})
              (a (flow/map inc))
              (b (flow/map inc) :in a)))
            (define g2 (flow outer
              (in (flow/source src))
              (sub (flow/subflow inner) :in in)
              (snk (flow/sink (lambda (x) x)) :in sub)))
            (define fl (flow/start g2))
            (await (settle! (lambda () (= :blocked-on-take (node-state fl 'in)))))
            (define s (flow/inspect fl))
            (list (has? (get s :nodes) 'sub/a) (.Contains (flow/->ascii s) "blocked-on-take") (.Contains (flow/->mermaid s) "sub"))
            """));
    }

    [Fact]
    public async Task A_graph_with_a_subflow_is_inspected_by_the_ids_that_would_run()
    {
        Assert.Equal("(true false)", await Go("""
            (define inner (flow inner
              (:inputs {:in a})
              (:outputs {:out b})
              (a (flow/map inc))
              (b (flow/map inc) :in a)))
            (define g2 (flow outer
              (in (flow/source src))
              (sub (flow/subflow inner) :in in)
              (snk (flow/sink (lambda (x) x)) :in sub)))
            (define s (flow/inspect g2))
            (list (has? (get s :nodes) 'sub/a) (has? (get s :nodes) 'sub))
            """));
    }

    [Fact]
    public async Task A_stopped_flow_with_a_failed_node_is_not_stuck_and_a_failed_status_always_is()
    {
        Assert.Equal("(false true :failed nil)", await Go("""
            (define base {:order '#(a) :nodes {'a {:kind :stage :state :failed :last-error {:at 1 :message "x"}}} :edges #()})
            (define stopped (flow/why-stuck (assoc base :status :stopped)))
            (define failed (flow/why-stuck (assoc (assoc base :status :failed) :nodes {'a {:kind :stage :state :done}})))
            (list (get stopped :stuck?) (get failed :stuck?) (get failed :reason) (get failed :bottleneck))
            """));
    }

    [Fact]
    public async Task A_late_inspect_with_an_older_time_does_not_erase_newer_samples()
    {
        Assert.Equal("(true)", await Go("""
            (define fl (flow/start g))
            (reset! now 2000) (flow/inspect fl)
            (reset! now 1000) (flow/inspect fl)
            (list (= '(2000) (map (lambda (x) (get x :at)) (deref (get fl :samples)))))
            """));
    }

    [Fact]
    public async Task The_snapshot_of_a_finished_flow_is_completed_and_every_node_done()
    {
        Assert.Equal("(:completed (:done :done :done) 3 nil)", await Go("""
            (define fl (flow/start g))
            (await (onto-chan! src (list 1 2 3)))
            (close! gate)
            (await (flow/wait fl))
            (define s (flow/inspect fl))
            (list (get s :status) (map (lambda (id) (get (get (get s :nodes) id) :state)) (get s :order))
                  (get (get (get s :nodes) 'snk) :in) (get s :diagnosis))
            """));
    }

    [Fact]
    public async Task Rates_are_per_second_over_a_sliding_window_of_the_injected_clock()
    {
        Assert.Equal("(true true true)", await Go("""
            (define fl (flow/start g))
            (define (rate-in) (get (get (get (flow/inspect fl) :nodes) 'in) :rate))
            (define (pulled n) (settle! (lambda () (= n (get (get (flow/%node-stats fl) 'in) :in)))))
            (reset! now 0)
            (rate-in)
            (await (onto-chan! src (list 1 2 3) :keep-open))
            (await (pulled 3))
            (reset! now 1000)
            (define r1 (get (rate-in) :in))
            (await (onto-chan! src (list 4 5) :keep-open))
            (await (pulled 5))
            (reset! now 2000)
            (define r2 (get (rate-in) :in))
            (reset! now 10000)
            (define r3 (get (rate-in) :in))
            (list (= 3.0 r1) (= 2.5 r2) (= 0.0 r3))
            """));
    }

    [Fact]
    public async Task A_snapshot_of_a_running_flow_is_drawn_by_every_renderer()
    {
        Assert.Equal("(true true true true true)", await Go("""
            (define fl (flow/start g))
            """ + Jam + """
            (define s (flow/inspect fl))
            (define ascii (flow/->ascii s))
            (list (.Contains ascii "blocked-on-put") (.Contains (flow/->mermaid s) ":::")
                  (.Contains (flow/->dot s) "digraph") (.StartsWith (flow/->svg s) "<svg")
                  (.Contains ascii "snk"))
            """));
    }

    [Fact]
    public async Task A_snapshot_of_a_graph_that_was_not_started_is_created_and_idle()
    {
        Assert.Equal("(:created (:idle :idle :idle) true)", await Go("""
            (define s (flow/inspect g))
            (list (get s :status) (map (lambda (id) (get (get (get s :nodes) id) :state)) (get s :order))
                  (.Contains (flow/->ascii s) "snk"))
            """));
    }

    [Fact]
    public async Task Inspecting_a_hundred_node_flow_four_times_a_second_is_cheap()
    {
        Assert.Equal("true", await Go("""
            (define (add graph id descriptor & refs) (flow/append-node graph id (flow/node descriptor refs {:id id})))
            (define big0
              (reduce (lambda (gr i) (add gr (symbol (str "n" i)) (flow/map inc) (symbol (str "n" (dec i)))))
                      (add (flow/graph 'big) 'n0 (flow/source src))
                      (range 1 99)))
            (define big (add big0 'end (flow/sink (lambda (x) x)) 'n98))
            (define fl (flow/start big))
            ; The fastest of five bursts, so that a moment when the machine is busy with other tests does not count.
            (define (burst n)
              (let (sw (System.Diagnostics.Stopwatch:StartNew))
                (doseq (i (range 4)) (flow/inspect fl))
                (.ElapsedMilliseconds sw)))
            (define ms (apply min (map burst (range 5))))
            (flow/stop fl)
            (< ms 500)
            """));
    }

    // ---- why-stuck

    [Fact]
    public async Task A_blocked_sink_is_the_bottleneck_of_the_chain_that_waits_for_it()
    {
        Assert.Equal("(true snk :blocked-sink #(in m snk) true)", await Go("""
            (define fl (flow/start g))
            """ + Jam + """
            (define w (flow/why-stuck fl))
            (define s (flow/inspect fl))
            (list (get w :stuck?) (get w :bottleneck) (get w :reason) (get w :chain)
                  (= (get s :diagnosis) {:bottleneck 'snk :reason :blocked-sink}))
            """));
    }

    [Fact]
    public async Task A_busy_each_stage_is_a_blocked_sink()
    {
        Assert.Equal("(m :blocked-sink)", await Go("""
            (define g2 (flow eaching
              (defaults :buffer 1)
              (in (flow/source src))
              (m (flow/each (async-lambda (x) (<! gate))) :in in)))
            (define fl (flow/start g2))
            (await (onto-chan! src (range 8) :keep-open))
            (await (settle! (lambda () (and (= :running (node-state fl 'm)) (= :blocked-on-put (node-state fl 'in))))))
            (define w (flow/why-stuck fl))
            (list (get w :bottleneck) (get w :reason))
            """));
    }

    [Fact]
    public async Task A_busy_stage_that_holds_up_its_producer_is_a_slow_consumer()
    {
        Assert.Equal("(true m :slow-consumer #(in m) true)", await Go("""
            (define out (chan 100))
            (define g2 (flow slow
              (defaults :buffer 1)
              (in (flow/source src))
              (m (flow/map (async-lambda (x) (<! gate) x)) :in in)
              (snk (flow/sink out) :in m)))
            (define fl (flow/start g2))
            (await (onto-chan! src (range 8) :keep-open))
            (await (settle! (lambda () (and (= :running (node-state fl 'm)) (= :blocked-on-put (node-state fl 'in))))))
            (define w (flow/why-stuck fl))
            (list (get w :stuck?) (get w :bottleneck) (get w :reason) (get w :chain) (string? (get w :explanation)))
            """));
    }

    [Fact]
    public async Task A_failed_flow_is_stuck_on_the_node_that_failed()
    {
        Assert.Equal("(:failed true m :failed)", await Go("""
            (define g3 (flow bad
              (in (flow/source src))
              (m (flow/map (lambda (x) (raise-error "boom"))) :in in)
              (snk (flow/sink (lambda (x) x)) :in m)))
            (define fl (flow/start g3))
            (await (onto-chan! src (list 1) :keep-open))
            (define status (await (flow/wait fl)))
            (define w (flow/why-stuck fl))
            (list status (get w :stuck?) (get w :bottleneck) (get w :reason))
            """));
    }

    [Fact]
    public async Task A_paused_flow_is_stuck_with_no_bottleneck()
    {
        Assert.Equal("(true nil :paused)", await Go("""
            (define fl (flow/start g))
            (await (flow/pause fl))
            (define w (flow/why-stuck fl))
            (list (get w :stuck?) (get w :bottleneck) (get w :reason))
            """));
    }

    [Fact]
    public async Task A_flow_that_nothing_feeds_is_starved_at_its_source()
    {
        Assert.Equal("(true in :starved #(in))", await Go("""
            (define fl (flow/start g))
            (await (settle! (lambda () (= :blocked-on-take (node-state fl 'in)))))
            (define w (flow/why-stuck fl))
            (list (get w :stuck?) (get w :bottleneck) (get w :reason) (get w :chain))
            """));
    }

    [Fact]
    public async Task A_finished_flow_is_not_stuck()
    {
        Assert.Equal("(false nil nil)", await Go("""
            (define fl (flow/start g))
            (close! gate) (close! src)
            (await (flow/wait fl))
            (define w (flow/why-stuck fl))
            (list (get w :stuck?) (get w :bottleneck) (get (flow/inspect fl) :diagnosis))
            """));
    }

    [Fact]
    public async Task Why_stuck_is_a_pure_function_of_a_snapshot_and_names_an_unbalanced_merge()
    {
        Assert.Equal("(true mg :unbalanced-input #(a mg))", await Go("""
            (define snap
              {:status :running :order '#(a mg)
               :nodes {'a {:kind :source :state :blocked-on-put :workers #(0 1)}
                       'mg {:kind :merge :state :blocked-on-take :workers #(0 1)}}
               :edges #({:from 'a :port nil :to 'mg :pending-puts 1 :pending-takes 0 :depth 1 :cap 1})})
            (define w (flow/why-stuck snap))
            (list (get w :stuck?) (get w :bottleneck) (get w :reason) (get w :chain))
            """));
    }

    // ---- subscribe

    [Fact]
    public async Task A_subscriber_gets_a_snapshot_on_each_tick_and_stops_when_it_unsubscribes()
    {
        Assert.Equal("(:running :running)", await Go("""
            (define ticks (chan))
            (reset! flow/%timer (lambda (ms) ticks))
            (define got (atom '()))
            (define fl (flow/start g))
            (define unsub (flow/subscribe fl (lambda (s) (swap! got (lambda (xs) (cons (get s :status) xs)))) :every 100))
            (await (settle! (lambda () (= 1 (count (deref got))))))
            (await (chan-put ticks :t))
            (await (settle! (lambda () (= 2 (count (deref got))))))
            (unsub)
            (close! gate) (close! src)
            (await (flow/wait fl))
            (deref got)
            """));
    }

    [Fact]
    public async Task A_subscriber_gets_one_final_snapshot_when_the_flow_ends()
    {
        Assert.Equal("(:completed :running)", await Go("""
            (reset! flow/%timer (lambda (ms) (chan)))
            (define got (atom '()))
            (define fl (flow/start g))
            (flow/subscribe fl (lambda (s) (swap! got (lambda (xs) (cons (get s :status) xs)))))
            (await (settle! (lambda () (= 1 (count (deref got))))))
            (close! gate) (close! src)
            (await (flow/wait fl))
            (await (settle! (lambda () (= 2 (count (deref got))))))
            (deref got)
            """));
    }

    [Fact]
    public async Task Subscribing_to_a_flow_that_has_ended_gives_one_snapshot()
    {
        Assert.Equal("(:completed)", await Go("""
            (define got (atom '()))
            (define fl (flow/start g))
            (close! gate) (close! src)
            (await (flow/wait fl))
            (flow/subscribe fl (lambda (s) (swap! got (lambda (xs) (cons (get s :status) xs)))))
            (await (settle! (lambda () (= 1 (count (deref got))))))
            (deref got)
            """));
    }

    // ---- display and watch

    [Fact]
    public async Task A_running_flow_is_displayed_as_its_current_snapshot()
    {
        Assert.Equal("(nil (\"text/plain\" \"text/vnd.mermaid\" \"image/svg+xml\") true)", await Go("""
            (define fl (flow/start g))
            (define p (%display-parts fl))
            (list (first p) (map first (second p)) (.Contains (first (rest (first (second p)))) "snk"))
            """));
    }

    [Fact]
    public async Task Display_bang_gives_a_value_to_the_hosts_display_sink()
    {
        _evaluator.DisplaySink = d => { lock (_shown) _shown.Add(d); };
        await Run("""(display! (update-display "x" (show-mermaid "graph TD; A-->B")))""");
        Assert.Equal(["x"], _shown.Select(d => d.UpdateId));
        Assert.Equal("graph TD; A-->B", _shown[0].PlainText);
    }

    [Fact]
    public async Task Watch_replaces_one_display_in_place_with_each_snapshot_until_stopped()
    {
        _evaluator.DisplaySink = d => { lock (_shown) _shown.Add(d); };
        await Go("""
            (define ticks (chan))
            (reset! flow/%timer (lambda (ms) ticks))
            (define fl (flow/start g))
            (define h (watch fl :every 250))
            """);
        await Until(() => Count() == 1);
        await Run("(await (chan-put ticks :t))");
        await Until(() => Count() == 2);
        Assert.Equal("true", await Run("(= :flow-watch (get h :kind))"));
        await Run("(stop-watch h)");
        Display[] frames;
        lock (_shown) frames = [.. _shown];
        Assert.Single(frames.Select(f => f.UpdateId).Distinct());
        Assert.StartsWith("flow-", frames[0].UpdateId);
        Assert.Contains(frames[0].Bundle, e => e.Key == "image/svg+xml");
        Assert.Contains("snk", frames[1].PlainText);
    }

    [Fact]
    public async Task Watch_emits_the_final_frame_when_the_flow_ends_without_keeping_it_alive()
    {
        _evaluator.DisplaySink = d => { lock (_shown) _shown.Add(d); };
        await Go("""
            (reset! flow/%timer (lambda (ms) (chan)))
            (define fl (flow/start g))
            (watch fl)
            """);
        await Until(() => Count() == 1);
        Assert.Equal("(:completed)", await Run("""
            (close! gate) (close! src)
            (list (await (flow/wait fl)))
            """));
        await Until(() => Count() == 2);
        lock (_shown) Assert.Contains("done", _shown[^1].PlainText);
    }

    private int Count() { lock (_shown) return _shown.Count; }
}
