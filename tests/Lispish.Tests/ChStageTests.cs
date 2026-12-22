using Lispish;

namespace Lispish.Tests;

/// <summary>The eager ch/ stages: functions that run a stage on channels now, and give the output channel.</summary>
[Collection(RunsAloneCollection.Name)]
public class ChStageTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 4 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    // ---- map, filter, mapcat, distinct

    [Fact]
    public async Task Map_applies_the_function_and_closes_the_output() =>
        Assert.Equal("#(2 3 4)", await Run("(await (ch/into #() (ch/map inc (to-chan '(1 2 3)))))"));

    [Fact]
    public async Task Map_gives_nothing_for_a_nil_result() =>
        Assert.Equal("#(1 3)", await Run("""
            (await (ch/into #() (ch/map (lambda (x) (if (odd? x) x nil)) (to-chan '(1 2 3 4)))))
            """));

    [Fact]
    public async Task Map_awaits_a_function_that_gives_a_task() =>
        Assert.Equal("#(2 4 6)", await Run("""
            (await (ch/into #() (ch/map (async-lambda (x) (<! (timeout 1)) (* x 2)) (to-chan '(1 2 3)))))
            """));

    [Fact]
    public async Task Filter_passes_the_items_the_predicate_accepts() =>
        Assert.Equal("#(2 4)", await Run("(await (ch/into #() (ch/filter even? (to-chan '(1 2 3 4 5)))))"));

    [Fact]
    public async Task Mapcat_emits_the_items_of_each_result_in_order() =>
        Assert.Equal("#(1 2 2 3 3 3)", await Run("""
            (await (ch/into #() (ch/mapcat (lambda (x) (map (lambda (i) x) (range x))) (to-chan '(1 2 3)))))
            """));

    [Fact]
    public async Task Distinct_passes_an_item_once_and_by_a_key() =>
        Assert.Equal("(#(1 2 3) #(1 2))", await Run("""
            (list (await (ch/into #() (ch/distinct (to-chan '(1 2 1 3 2)))))
                  (await (ch/into #() (ch/distinct :by even? (to-chan '(1 2 3 4))))))
            """));

    // ---- ordering and parallelism

    [Fact]
    public async Task Ordered_keeps_the_input_order_though_a_later_item_finishes_first() =>
        Assert.Equal("#(1 2 3 4)", await Run("""
            (await (ch/into #() (ch/map (async-lambda (x) (when (= x 1) (<! (timeout 60))) x)
                                        :parallel 4 (to-chan '(1 2 3 4)))))
            """));

    [Fact]
    public async Task Unordered_emits_in_completion_order() =>
        Assert.Equal("(2 1)", await Run("""
            (define gate (chan))
            (define out (ch/map (async-lambda (x) (when (= x 1) (<! gate)) x)
                                :parallel 2 :ordered false (to-chan '(1 2))))
            (let (a (<! out))
              (close! gate)
              (list a (await (chan-take out))))
            """));

    [Fact]
    public async Task Parallel_runs_that_many_calls_at_once() =>
        Assert.Equal("4", await Run("""
            (define active (atom 0))
            (define most (atom 0))
            (define (note n) (swap! most (lambda (m) (max m n))))
            (await (ch/each (async-lambda (x)
                              (note (swap! active inc))
                              (while (< (deref most) 4) (<! (timeout 1)))
                              (swap! active dec))
                            :parallel 4 (to-chan (range 8))))
            (deref most)
            """));

    // ---- errors

    [Fact]
    public async Task An_error_in_the_middle_of_a_chain_stops_the_producer_and_reaches_the_end() =>
        Assert.Equal("(true true)", await Run("""
            (define src (chan 1))
            (define producer (go (let (i (atom 0)) (while (>! src (swap! i inc)) nil) :stopped)))
            (define end
              (->> src
                   (ch/map inc)
                   (ch/map (lambda (x) (if (= x 5) (throw (new System.InvalidOperationException "boom")) x)) :parallel 2)
                   (ch/filter pos?)
                   (ch/map str)))
            (define message
              (try (await (ch/each (lambda (x) x) end)) false
                (catch System.Exception e (.Contains (.Message e) "boom"))))
            (list message (equals :stopped (await producer)))
            """));

    [Fact]
    public async Task A_taker_of_the_output_is_given_the_error_after_the_results_before_it() =>
        Assert.Equal("(2 \"boom\")", await Run("""
            (define out (ch/map (lambda (x) (if (= x 2) (throw (new System.InvalidOperationException "boom")) x))
                                :buffer 4 (to-chan '(1 2))))
            (define-async (read)
              (list (+ 1 (<! out)) (try (<! out) (catch System.Exception e (.Message e)))))
            (await (read))
            """));

    [Fact]
    public async Task An_error_closed_input_closes_the_output_with_that_error() =>
        Assert.Equal("\"upstream\"", await Run("""
            (define in (chan 1))
            (close! in (new System.InvalidOperationException "upstream"))
            (try (await (ch/each (lambda (x) x) (ch/map inc in))) (catch System.Exception e (.Message e)))
            """));

    [Fact]
    public async Task Skip_on_error_drops_the_item() =>
        Assert.Equal("#(1 3)", await Run("""
            (await (ch/into #() (ch/map (lambda (x) (if (= x 2) (throw (new System.InvalidOperationException "x")) x))
                                        :on-error :skip (to-chan '(1 2 3)))))
            """));

    [Fact]
    public async Task Retry_calls_again_after_a_failure() =>
        Assert.Equal("(#(1 2) 4)", await Run("""
            (define calls (atom 0))
            (define result
              (await (ch/into #() (ch/map (lambda (x)
                                            (if (and (= x 2) (< (swap! calls inc) 3))
                                                (throw (new System.InvalidOperationException "again"))
                                                x))
                                          :retry 3 :backoff 1 (to-chan '(1 2))))))
            (list result (+ (deref calls) 1))
            """));

    [Fact]
    public async Task Drop_if_skips_the_item_before_the_function() =>
        Assert.Equal("#(2 6)", await Run("""
            (await (ch/into #() (ch/map (lambda (x) (* x 2)) :drop-if even? (to-chan '(1 2 3)))))
            """));

    [Fact]
    public async Task An_unknown_option_is_refused() =>
        Assert.Contains("unknown option :nope", await Run("""
            (try (ch/map inc :nope 1 (chan)) (catch System.Exception e (.Message e)))
            """));

    // ---- early close

    [Fact]
    public async Task Take_closes_the_output_and_the_input_after_n() =>
        Assert.Equal("(#(1 2 3) true)", await Run("""
            (define src (chan 1))
            (define producer (go (let (i (atom 0)) (while (>! src (swap! i inc)) nil) :stopped)))
            (define taken (await (ch/into #() (ch/take 3 src))))
            (list taken (equals :stopped (await producer)))
            """));

    [Fact]
    public async Task Closing_the_output_stops_the_producer() =>
        Assert.Equal("true", await Run("""
            (define src (chan 1))
            (define producer (go (let (i (atom 0)) (while (>! src (swap! i inc)) nil) :stopped)))
            (define out (ch/map inc :parallel 3 src))
            (await (go (<! out) (close! out)))
            (equals :stopped (await producer))
            """));

    // ---- batch

    [Fact]
    public async Task Batch_groups_by_size_and_emits_the_rest() =>
        Assert.Equal("#(#(1 2 3) #(4 5 6) #(7))", await Run("""
            (await (ch/into #() (ch/batch 3 (to-chan (range 1 8)))))
            """));

    [Fact]
    public async Task Batch_emits_a_partial_batch_after_the_timeout() =>
        Assert.Equal("(#(1 2) nil)", await Run("""
            (define in (chan 4))
            (define out (ch/batch 10 :timeout 30 in))
            (offer! in 1) (offer! in 2)
            (define-async (read)
              (let (first (<! out))
                (close! in)
                (list first (<! out))))
            (await (read))
            """));

    // ---- backpressure and leaks

    [Fact]
    public async Task A_slow_consumer_bounds_the_producer() =>
        Assert.Equal("(2 true)", await Run("""
            (define produced (atom 0))
            (define src (chan))
            (define producer (go (while (>! src (swap! produced inc)) nil)))
            (define out (ch/map identity :buffer 2 src))
            (await (go (while (< (get (chan-info out) :count) 2) (<! (timeout 5)))
                       (<! (timeout 50))))
            (let (n (deref produced))
              (close! out)
              (list (get (chan-info out) :capacity) (< n 8)))
            """));

    [Fact]
    public async Task Nothing_is_left_pending_when_a_chain_has_drained() =>
        Assert.Equal("true", await Run("""
            (define a (to-chan (range 50)))
            (define b (ch/map inc :parallel 3 a))
            (define c (ch/filter even? b))
            (await (ch/each (lambda (x) x) :parallel 2 c))
            (every? (lambda (ch)
                      (let (i (chan-info ch))
                        (and (zero? (get i :pending-puts)) (zero? (get i :pending-takes)) (get i :closed?))))
                    (list a b c))
            """));

    [Fact]
    public async Task Ten_thousand_items_go_through_a_chain_in_order() =>
        Assert.Equal("(10000 1 10000 true)", await Run("""
            (define result
              (await (ch/into #() (->> (to-chan (range 1 10001))
                                       (ch/map inc :parallel 4)
                                       (ch/filter pos? :parallel 2 :buffer 8)
                                       (ch/map dec :parallel 3)))))
            (list (count result) (first result) (last result) (equals result (apply vector (range 1 10001))))
            """));

    [Fact]
    public async Task Ten_thousand_items_unordered_sum_correctly() =>
        Assert.Equal("50005000", await Run("""
            (await (ch/reduce + 0 (ch/map identity :parallel 8 :ordered false (to-chan (range 1 10001)))))
            """));

    // ---- other stages

    [Fact]
    public async Task Merge_gives_the_items_of_every_input_and_closes_after_all() =>
        Assert.Equal("(1 2 3 4)", await Run("""
            (sort (await (ch/into '() (ch/merge (to-chan '(1 2)) (to-chan '(3 4))))))
            """));

    [Fact]
    public async Task Merge_takes_its_options_first() =>
        Assert.Equal("2", await Run("""
            (get (chan-info (ch/merge :buffer 2 (chan) (chan))) :capacity)
            """));

    [Fact]
    public async Task Split_sends_each_item_to_the_port_that_classify_names() =>
        Assert.Equal("(#(2 4) #(1 3))", await Run("""
            (define ports (ch/split (lambda (x) (if (even? x) :even :odd)) :ports #(:even :odd) :buffer 4 (to-chan '(1 2 3 4))))
            (list (await (ch/into #() (get ports :even))) (await (ch/into #() (get ports :odd))))
            """));

    [Fact]
    public async Task Split_keeps_feeding_the_open_ports_when_one_is_closed_and_counts_what_it_drops() =>
        Assert.Equal("(#(1 3 5) 3 3)", await Run("""
            (define in (chan))
            (define ports (ch/split (lambda (x) (if (even? x) :even :odd)) :ports #(:even :odd) :buffer 8 in))
            (close! (get ports :even))
            (onto-chan! in '(1 2 3 4 5 6))
            (define odds (await (ch/into #() (get ports :odd))))
            (list odds (get (chan-info (get ports :even)) :dropped) (get (chan-info (get ports :even)) :in))
            """));

    [Fact]
    public async Task Split_closes_its_input_once_every_port_is_closed() =>
        Assert.Equal("(true false)", await Run("""
            (define in (chan))
            (define ports (ch/split (lambda (x) (if (even? x) :even :odd)) :ports #(:even :odd) in))
            (close! (get ports :even))
            (close! (get ports :odd))
            (define-async (feed) (list (>! in 1) (>! in 2)))
            (await (feed))
            """));

    [Fact]
    public async Task Pipe_copies_to_the_given_channel_and_closes_it() =>
        Assert.Equal("(#(1 2) true)", await Run("""
            (define to (chan 4))
            (define result (ch/pipe to (to-chan '(1 2))))
            (list (await (ch/into #() to)) (equals result to))
            """));

    [Fact]
    public async Task Each_gives_a_task_for_when_the_input_has_drained() =>
        Assert.Equal("(6 nil)", await Run("""
            (define sum (atom 0))
            (define task (ch/each (lambda (x) (swap! sum + x)) (to-chan '(1 2 3))))
            (list (do (await task) (deref sum)) (await task))
            """));

    [Fact]
    public async Task Sink_puts_to_a_channel_or_calls_a_function() =>
        Assert.Equal("(#(1 2) 3)", await Run("""
            (define to (chan 4))
            (await (ch/sink to (to-chan '(1 2))))
            (define n (atom 0))
            (await (ch/sink (lambda (x) (swap! n + x)) (to-chan '(1 2))))
            (list (do (close! to) (await (ch/into #() to))) (deref n))
            """));

    [Fact]
    public async Task Reduce_and_into_collect_the_input() =>
        Assert.Equal("(10 (1 2 3))", await Run("""
            (list (await (ch/reduce + 0 (to-chan '(1 2 3 4))))
                  (await (ch/into '() (to-chan '(1 2 3)))))
            """));

    [Fact]
    public async Task A_parallel_ordered_failure_comes_after_the_results_before_it() =>
        Assert.Equal("(#(1 2) \"boom\")", await Run("""
            (define out (ch/map (async-lambda (x)
                                  (if (= x 3) (throw (new System.InvalidOperationException "boom")) x))
                                :parallel 3 :buffer 8 (to-chan '(1 2 3 4 5))))
            (define-async (read)
              (let (a (<! out) b (<! out))
                (list (vector a b) (try (<! out) (catch System.Exception e (.Message e))))))
            (await (read))
            """));

    [Fact]
    public async Task Each_throws_the_error_of_its_function_and_closes_its_input() =>
        Assert.Equal("(\"boom\" true)", await Run("""
            (define in (chan 4))
            (offer! in 1) (offer! in 2)
            (list (try (await (ch/each (lambda (x) (throw (new System.InvalidOperationException "boom"))) in))
                    (catch System.Exception e (.Message e)))
                  (get (chan-info in) :closed?))
            """));

    [Fact]
    public async Task Split_fails_for_an_item_whose_class_is_not_a_port() =>
        Assert.Contains("not one of the ports", await Run("""
            (define ports (ch/split (lambda (x) :other) :ports #(:a) (to-chan '(1))))
            (try (await (ch/into #() (get ports :a))) (catch System.Exception e (.Message e)))
            """));

    [Fact]
    public async Task Split_skips_an_item_that_is_dropped() =>
        Assert.Equal("(#(2) #())", await Run("""
            (define ports (ch/split (lambda (x) :a) :ports #(:a :b) :drop-if odd? (to-chan '(1 2 3))))
            (list (await (ch/into #() (get ports :a))) (await (ch/into #() (get ports :b))))
            """));

    [Fact]
    public async Task Split_needs_ports_that_are_a_collection() =>
        Assert.Contains("ch/split", await Run("""
            (try (ch/split identity :ports :a (chan)) (catch System.Exception e (.Message e)))
            """));

    [Fact]
    public async Task Batch_gives_the_partial_batch_before_an_input_error() =>
        Assert.Equal("(#(1 2) \"up\")", await Run("""
            (define in (chan 4))
            (offer! in 1) (offer! in 2)
            (close! in (new System.InvalidOperationException "up"))
            (define out (ch/batch 3 in))
            (define-async (read)
              (list (<! out) (try (<! out) (catch System.Exception e (.Message e)))))
            (await (read))
            """));

    [Fact]
    public async Task A_drop_if_that_throws_is_skipped_under_on_error_skip() =>
        Assert.Equal("#(2)", await Run("""
            (await (ch/into #() (ch/map identity :on-error :skip
                                        :drop-if (lambda (x) (if (= x 1) (throw (new System.InvalidOperationException "p")) false))
                                        (to-chan '(1 2)))))
            """));

    [Fact]
    public async Task Into_refuses_a_non_channel_at_the_call() =>
        Assert.Contains("expected a channel", await Run("""
            (try (ch/into #() 5) (catch System.Exception e (.Message e)))
            """));

    // ---- the stage table

    [Fact]
    public async Task The_stage_table_runs_each_op_with_the_ch_function() =>
        Assert.Equal("(true true true true true true true true true)", await Run("""
            (map (lambda (op)
                   (let (run (get (flow/stage op) :run))
                     (not (nil? run))))
                 '(:map :filter :mapcat :batch :distinct :each :split :merge :sink))
            """));
}
