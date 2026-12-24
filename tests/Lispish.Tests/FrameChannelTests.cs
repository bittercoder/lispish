using Lispish;

namespace Lispish.Tests;

/// <summary>Frames on channels, between processes and through flows: f/batch and f/from-chan.</summary>
[Collection(RunsAloneCollection.Name)]
public class FrameChannelTests : IDisposable
{
    private const string Setup = """
        (require lispish.frames :as f)
        (define df (f/columns :n #(1 2 3 4 5) :word #("a" "b" nil "d" "e")))

        """;

    private readonly Evaluator _evaluator = new() { ProcessThreads = 4 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private async Task<string> Run(string source) =>
        (await _evaluator.EvalAllAsync(Setup + source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();

    // ---- batches

    [Fact]
    public async Task A_frame_is_cut_into_frames_that_keep_its_columns() =>
        Assert.Equal("(#(#(2 2) #(2 2) #(1 2)) #(:n :word) #(:string))", await Run("""
            (define parts (await (ch/into #() (f/batch 2 df))))
            (list (apply vector (map f/shape parts))
                  (f/column-names (nth 2 parts))
                  (apply vector (rest (f/column (f/schema (nth 1 parts)) :type))))
            """));

    [Fact]
    public async Task Rows_from_a_channel_are_made_into_frames() =>
        Assert.Equal("#(#(1 2) #(3 4) #(5))", await Run("""
            (apply vector (map (lambda (part) (f/column part :n))
                               (await (ch/into #() (f/batch 2 (to-chan df))))))
            """));

    [Fact]
    public async Task A_batch_that_is_not_full_is_given_after_the_timeout() =>
        Assert.Equal("#(1 1)", await Run("""
            (define rows (chan))
            (define batches (f/batch 100 :timeout 5 rows))
            (>! rows {:n 1})
            (f/shape (<! batches))
            """));

    [Fact]
    public async Task A_buffer_holds_frames_that_are_ready() =>
        Assert.Equal(":fixed", await Run("(get (chan-info (f/batch 2 :buffer 3 df)) :kind)"));

    [Fact]
    public async Task No_batch_comes_of_an_empty_source() =>
        Assert.Equal("(#() #())", await Run("""
            (list (await (ch/into #() (f/batch 2 (f/head df 0))))
                  (await (ch/into #() (f/batch 2 (to-chan '())))))
            """));

    [Fact]
    public async Task A_producer_waits_for_the_consumer_and_stops_when_it_closes() =>
        Assert.Equal("(true :stopped)", await Run("""
            (define rows (chan))
            (define producer
              (go (let (i (atom 0))
                    (while (>! rows {:n (swap! i inc)}) nil)
                    :stopped)))
            (define batches (f/batch 2 rows))
            (define first-batch (<! batches))
            (close! batches)
            (list (f/frame? first-batch) (await producer))
            """));

    [Fact]
    public async Task A_frame_source_stops_when_its_channel_is_closed() =>
        Assert.Equal("nil", await Run("""
            (define batches (f/batch 1 df))
            (<! batches)
            (close! batches)
            (<! (timeout 5))
            (<! batches)
            """));

    [Fact]
    public async Task The_error_of_a_source_reaches_the_taker_after_the_rows_before_it() =>
        Assert.Equal("(#(1) \"disk gone\")", await Run("""
            (define rows (chan 4))
            (>! rows {:n 1})
            (close! rows "disk gone")
            (define batches (f/batch 10 rows))
            (list (f/column (<! batches) :n)
                  (try (<! batches) (catch System.Exception e (.Message e))))
            """));

    // ---- from-chan

    [Fact]
    public async Task The_rows_of_a_channel_are_collected_into_a_frame() =>
        Assert.Equal("#(1 2 3 4 5)", await Run("(f/column (await (f/from-chan (to-chan df))) :n)"));

    [Fact]
    public async Task The_frames_of_a_channel_are_appended_and_keep_their_column_order() =>
        Assert.Equal("(#(:n :word) true)", await Run("""
            (define all (await (f/from-chan (f/batch 2 df))))
            (list (f/column-names all) (= all df))
            """));

    [Fact]
    public async Task Rows_and_frames_can_be_mixed() =>
        Assert.Equal("#(0 1 2 3 4 5 6)", await Run("""
            (f/column (await (f/from-chan (to-chan (list {:n 0} df {:n 6})))) :n)
            """));

    [Fact]
    public async Task An_empty_channel_gives_an_empty_frame() =>
        Assert.Equal("#(0 0)", await Run("(f/shape (await (f/from-chan (to-chan '()))))"));

    [Fact]
    public async Task The_error_of_a_channel_is_thrown_by_the_task() =>
        Assert.Equal("\"disk gone\"", await Run("""
            (define rows (chan 1))
            (close! rows "disk gone")
            (try (await (f/from-chan rows)) (catch System.Exception e (.Message e)))
            """));

    [Fact]
    public async Task A_value_that_is_not_a_row_closes_the_channel_so_that_its_producer_stops() =>
        Assert.Equal("(true :stopped)", await Run("""
            (define rows (chan))
            (define producer (go (while (>! rows 5) nil) :stopped))
            (define failed (try (await (f/from-chan rows)) false (catch System.Exception e true)))
            (list failed (await producer))
            """));

    [Fact]
    public async Task A_long_channel_of_rows_is_collected_without_running_out_of_stack() =>
        Assert.Equal("#(100000 1)", await Run("(f/shape (await (f/from-chan (to-chan (map (=> n {:n n}) (range 100000))))))"));

    [Fact]
    public async Task A_sequence_that_throws_on_its_way_to_a_channel_does_not_give_a_short_frame() =>
        Assert.Equal("true", await Run("""
            (define rows (to-chan (map (=> n (if (= n 3) (raise-error "boom") {:n n})) (range 6))))
            (try (await (f/from-chan rows)) (catch System.Exception e (.StartsWith (.Message e) "boom")))
            """));

    // ---- processes

    [Fact]
    public async Task A_frame_is_sent_and_spawned_with_under_the_strict_check() =>
        Assert.Equal("(true 5 5)", await Run("""
            (sharing-check :strict)
            (define out (chan 2))
            (define p (spawn (async-lambda (given)
                               (receive sent (do (>! out (count given)) (>! out (count sent))))) df))
            (send p df)
            (list (immutable? df) (<! out) (<! out))
            """));

    [Fact]
    public async Task A_frame_that_holds_something_mutable_is_copied_when_sent() =>
        Assert.Equal("(1 1 1)", await Run("""
            (define table (mutable-dict (:a 1)))
            (define holding (f/columns :t (vector table)))
            (define out (chan 3))
            (define go-on (chan))
            (define p (spawn (async-lambda ()
                               (receive (list :both whole part grouped)
                                 (do (<! go-on)
                                     (>! out (.Count (f/cell whole 0 :t)))
                                     (>! out (.Count (get (first part) :t)))
                                     (>! out (.Count (f/cell (f/agg grouped :u (first :t)) 0 :t))))))))
            (send p (list :both holding (rest (f/columns :t (vector 0 table))) (f/group-by holding :t)))
            (.Add table :b 2)
            (close! go-on)
            (list (<! out) (<! out) (<! out))
            """));

    // ---- flows

    [Fact]
    public async Task Frames_go_through_a_flow_that_ends_in_a_frame() =>
        Assert.Equal("#(1 4 9 16 25)", await Run("""
            (define out (chan))
            (define result (f/from-chan out))
            (flow squares
              (parts (flow/source (f/batch 2 df)))
              (square (flow/map (lambda (part) (f/with part :n (* :n :n)))) :in parts)
              (collected (flow/sink out :close-sink true) :in square))
            (await (flow/run squares))
            (f/column (await result) :n)
            """));
}
