#pragma warning disable xUnit1051 // These tests bound their waits with their own time limit.
using System.Threading.Channels;
using Lispish;

namespace Lispish.Tests;

/// <summary>The adapters between Lispish channels and System.Threading.Channels, IAsyncEnumerable and CancellationToken.</summary>
[Collection(RunsAloneCollection.Name)]
public class ChannelInteropTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 1 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private async Task<string> Run(string source) => (await _evaluator.EvalAllAsync(source).WaitAsync(Limit)).ToSyntax();

    // A task that fails inside an await reaches the caller as an EvalException that holds the real exception.
    private async Task<TException> Fails<TException>(string source) where TException : Exception
    {
        var thrown = await Assert.ThrowsAsync<EvalException>(() => Run(source));
        return Assert.IsAssignableFrom<TException>(thrown.InnerException);
    }

    private async Task<T> Get<T>(string source) =>
        (T)((DotNetObject)await _evaluator.EvalAllAsync(source).WaitAsync(Limit)).Value!;

    // ---- ->reader

    [Fact]
    public async Task A_reader_reads_what_is_put_on_the_channel()
    {
        var reader = await Get<ChannelReader<object>>("(define c (chan 3)) (offer! c 1) (offer! c \"two\") (->reader c)");
        Assert.True(reader.TryRead(out var one));
        Assert.Equal(1L, one);
        Assert.Equal("two", await reader.ReadAsync().AsTask().WaitAsync(Limit));
        Assert.False(reader.TryRead(out _));
    }

    [Fact]
    public async Task A_reader_waits_for_a_value_and_ends_when_the_channel_closes()
    {
        var reader = await Get<ChannelReader<object>>("(define c (chan)) (->reader c)");
        var waiting = reader.WaitToReadAsync().AsTask();
        Assert.False(waiting.IsCompleted);
        await Run("(await (chan-put c :a))").WaitAsync(Limit);
        Assert.True(await waiting.WaitAsync(Limit));
        Assert.True(reader.TryRead(out var item));
        Assert.Equal("a", item.ToString()!.TrimStart(':'));
        await Run("(close! c)");
        Assert.False(await reader.WaitToReadAsync().AsTask().WaitAsync(Limit));
        await reader.Completion.WaitAsync(Limit);
    }

    [Fact]
    public async Task ReadAllAsync_gives_every_value_then_ends()
    {
        var reader = await Get<ChannelReader<object>>("(define c (to-chan '(1 2 3))) (->reader c)");
        var all = new List<object>();
        await foreach (var item in reader.ReadAllAsync().WithCancellation(new CancellationTokenSource(Limit).Token)) all.Add(item);
        Assert.Equal([1L, 2L, 3L], all);
    }

    [Fact]
    public async Task A_reader_of_a_channel_closed_with_an_error_throws_it_once_drained()
    {
        var reader = await Get<ChannelReader<object>>("(define c (chan 2)) (offer! c 1) (close! c \"boom\") (->reader c)");
        Assert.Equal(1L, await reader.ReadAsync().AsTask().WaitAsync(Limit));
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => reader.WaitToReadAsync().AsTask().WaitAsync(Limit));
        Assert.Equal("boom", thrown.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.Completion.WaitAsync(Limit));
    }

    [Fact]
    public async Task Completion_finishes_when_a_closed_channel_is_empty_even_if_nobody_reads()
    {
        var reader = await Get<ChannelReader<object>>("(define c (chan 2)) (->reader c)");
        await Run("(close! c)");
        await reader.Completion.WaitAsync(Limit);
    }

    [Fact]
    public async Task Completion_finishes_when_a_closed_channel_is_drained_without_the_reader()
    {
        var reader = await Get<ChannelReader<object>>("(define c (chan 2)) (offer! c 1) (close! c) (->reader c)");
        Assert.False(reader.Completion.IsCompleted);
        await Run("(poll! c)");
        await reader.Completion.WaitAsync(Limit);
    }

    [Fact]
    public async Task A_cancelled_wait_to_read_leaves_the_value_for_the_next_read()
    {
        var reader = await Get<ChannelReader<object>>("(define c (chan 1)) (->reader c)");
        using var cancel = new CancellationTokenSource();
        var waiting = reader.WaitToReadAsync(cancel.Token).AsTask();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Limit));
        await Run("(offer! c 7)");
        Assert.Equal(7L, await reader.ReadAsync().AsTask().WaitAsync(Limit));
    }

    [Fact]
    public async Task A_promise_channel_has_no_reader() =>
        await Assert.ThrowsAsync<EvalException>(() => Run("(->reader (promise-chan))"));

    [Fact]
    public async Task Completion_finishes_when_the_last_value_is_read_after_the_channel_closed()
    {
        var reader = await Get<ChannelReader<object>>("(define c (chan)) (->reader c)");
        var waiting = reader.WaitToReadAsync().AsTask();
        await Run("(define put (chan-put c 9)) (close! c)");
        Assert.True(await waiting.WaitAsync(Limit));
        Assert.True(reader.TryRead(out _));
        await reader.Completion.WaitAsync(Limit);
    }

    [Fact]
    public async Task A_wait_to_read_that_is_cancelled_withdraws_its_take()
    {
        var reader = await Get<ChannelReader<object>>("(define c (chan)) (->reader c)");
        using var cancel = new CancellationTokenSource();
        var waiting = reader.WaitToReadAsync(cancel.Token).AsTask();
        Assert.Equal("1", await Run("(get (chan-info c) :pending-takes)"));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Limit));
        Assert.Equal("0", await Run("(get (chan-info c) :pending-takes)"));
        Assert.Equal("false", await Run("(offer! c 1)"));
    }

    // ---- ->writer

    [Fact]
    public async Task A_writer_puts_on_the_channel()
    {
        var writer = await Get<ChannelWriter<object>>("(define c (chan 2)) (->writer c)");
        Assert.True(writer.TryWrite(1));
        await writer.WriteAsync("two");
        Assert.False(writer.TryWrite(3));
        Assert.Equal("(1 \"two\")", await Run("(list (poll! c) (poll! c))"));
    }

    [Fact]
    public async Task A_write_to_a_full_channel_waits_for_room()
    {
        var writer = await Get<ChannelWriter<object>>("(define c (chan 1)) (->writer c)");
        await writer.WriteAsync(1);
        var second = writer.WriteAsync(2).AsTask();
        Assert.False(second.IsCompleted);
        Assert.Equal("1", await Run("(await (chan-take c))"));
        await second.WaitAsync(Limit);
        Assert.Equal("2", await Run("(poll! c)"));
    }

    [Fact]
    public async Task WaitToWrite_on_a_rendezvous_channel_finishes_when_a_taker_is_waiting()
    {
        var writer = await Get<ChannelWriter<object>>("(define c (chan)) (->writer c)");
        var waiting = writer.WaitToWriteAsync().AsTask();
        Assert.False(waiting.IsCompleted);
        Assert.False(writer.TryWrite(1));
        await Run("(define taken (chan-take c))");
        Assert.True(await waiting.WaitAsync(Limit));
        Assert.True(writer.TryWrite(1));
        Assert.Equal("1", await Run("(await taken)"));
    }

    [Fact]
    public async Task WaitToWrite_waits_for_room_in_a_full_buffer_and_ends_when_closed()
    {
        var writer = await Get<ChannelWriter<object>>("(define c (chan 1)) (offer! c 1) (->writer c)");
        var waiting = writer.WaitToWriteAsync().AsTask();
        Assert.False(waiting.IsCompleted);
        await Run("(poll! c)");
        Assert.True(await waiting.WaitAsync(Limit));
        Assert.True(writer.TryWrite(2));
        var again = writer.WaitToWriteAsync().AsTask();
        await Run("(close! c)");
        Assert.False(await again.WaitAsync(Limit));
        Assert.False(await writer.WaitToWriteAsync().AsTask().WaitAsync(Limit));
    }

    [Fact]
    public async Task A_cancelled_WaitToWrite_is_cancelled()
    {
        var writer = await Get<ChannelWriter<object>>("(define c (chan)) (->writer c)");
        using var cancel = new CancellationTokenSource();
        var waiting = writer.WaitToWriteAsync(cancel.Token).AsTask();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Limit));
    }

    [Fact]
    public async Task WaitToWrite_with_a_token_cancelled_by_a_taker_arriving_does_not_throw_from_Cancel()
    {
        var writer = await Get<ChannelWriter<object>>("(define c (chan)) (->writer c)");
        for (var i = 0; i < 200; i++)
        {
            using var cancel = new CancellationTokenSource();
            var waiting = writer.WaitToWriteAsync(cancel.Token).AsTask();
            await Run("(define t (chan-take c))");
            cancel.Cancel(); // must not throw, whichever way the race goes
            try { await waiting.WaitAsync(Limit); } catch (OperationCanceledException) { }
            await Run("(poll! c) (close! (chan)) (offer! c 1)");
        }
    }

    [Fact]
    public async Task WaitToWrite_with_a_cancelled_token_gives_a_cancelled_task()
    {
        var writer = await Get<ChannelWriter<object>>("(define c (chan)) (->writer c)");
        var task = writer.WaitToWriteAsync(new CancellationToken(true)).AsTask();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task TryComplete_closes_the_channel_with_the_error()
    {
        var writer = await Get<ChannelWriter<object>>("(define c (chan 1)) (->writer c)");
        Assert.True(writer.TryComplete(new InvalidOperationException("bad")));
        Assert.False(writer.TryComplete());
        Assert.Equal("true", await Run("(get (chan-info c) :closed?)"));
        await Assert.ThrowsAsync<ChannelClosedException>(() => writer.WriteAsync(1).AsTask());
        await Fails<InvalidOperationException>("(await (chan-take c))");
    }

    [Fact]
    public async Task A_null_cannot_be_written() =>
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            (await Get<ChannelWriter<object>>("(->writer (chan 1))")).TryWrite(null!));

    // ---- from-reader

    private void Expose(string name, object value) => _evaluator.Define(name, _ => new DotNetObject(value));

    [Fact]
    public async Task from_reader_feeds_a_channel_and_closes_it_when_the_reader_completes()
    {
        var source = Channel.CreateUnbounded<int>();
        Expose("src", source.Reader);
        await Run("(define c (from-reader (src) 2))");
        await source.Writer.WriteAsync(1);
        await source.Writer.WriteAsync(2);
        source.Writer.Complete();
        Assert.Equal("(1 2 nil)", await Run("(list (await (chan-take c)) (await (chan-take c)) (await (chan-take c)))"));
    }

    [Fact]
    public async Task from_reader_closes_the_channel_with_the_error_when_the_reader_faults()
    {
        var source = Channel.CreateUnbounded<string>();
        Expose("src", source.Reader);
        await Run("(define c (from-reader (src) 1))");
        await source.Writer.WriteAsync("a");
        source.Writer.Complete(new InvalidOperationException("source broke"));
        Assert.Equal("\"a\"", await Run("(await (chan-take c))"));
        var thrown = await Fails<InvalidOperationException>("(await (chan-take c))");
        Assert.Equal("source broke", thrown.Message);
    }

    [Fact]
    public async Task from_reader_applies_backpressure_through_the_channel()
    {
        var source = Channel.CreateBounded<int>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.Wait });
        for (var i = 0; i < 100; i++) await source.Writer.WriteAsync(i);
        Expose("src", source.Reader);
        await Run("(define c (from-reader (src) 3))");
        // The channel holds 3, and the pump holds one it is waiting to put: the rest stay in the source.
        await Task.Delay(200);
        Assert.InRange(source.Reader.Count, 96, 97);
        Assert.Equal("0", await Run("(await (chan-take c))"));
    }

    [Fact]
    public async Task from_reader_stops_when_the_channel_is_closed()
    {
        var source = Channel.CreateUnbounded<int>();
        Expose("src", source.Reader);
        await Run("(define c (from-reader (src))) (close! c)");
        await Task.Delay(100);
        await source.Writer.WriteAsync(1);
        await Task.Delay(100);
        Assert.Equal(1, source.Reader.Count);
    }

    [Fact]
    public async Task A_reader_that_is_not_one_is_an_error()
    {
        Expose("nope", new object());
        await Assert.ThrowsAsync<EvalException>(() => Run("(from-reader (nope))"));
    }

    // ---- to-writer and from-writer

    [Fact]
    public async Task to_writer_pumps_a_channel_into_a_writer_and_completes_it()
    {
        var sink = Channel.CreateUnbounded<int>();
        Expose("sink", sink.Writer);
        var pump = await Get<Task>("(to-writer (to-chan '(1 2 3)) (sink))");
        await pump.WaitAsync(Limit);
        var all = new List<int>();
        await foreach (var item in sink.Reader.ReadAllAsync().WithCancellation(new CancellationTokenSource(Limit).Token)) all.Add(item);
        Assert.Equal([1, 2, 3], all);
    }

    [Fact]
    public async Task to_writer_with_keep_open_leaves_the_writer_open()
    {
        var sink = Channel.CreateUnbounded<int>();
        Expose("sink", sink.Writer);
        await (await Get<Task>("(to-writer (to-chan '(1)) (sink) :keep-open)")).WaitAsync(Limit);
        Assert.False(sink.Reader.Completion.IsCompleted);
        Assert.True(sink.Reader.TryRead(out _));
    }

    [Fact]
    public async Task to_writer_passes_on_the_error_a_channel_was_closed_with()
    {
        var sink = Channel.CreateUnbounded<int>();
        Expose("sink", sink.Writer);
        await Run("(define c (chan 1)) (offer! c 5) (close! c \"oops\")");
        await (await Get<Task>("(to-writer c (sink))")).WaitAsync(Limit);
        Assert.Equal(5, await sink.Reader.ReadAsync());
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => sink.Reader.Completion.WaitAsync(Limit));
        Assert.Equal("oops", thrown.Message);
    }

    [Fact]
    public async Task to_writer_applies_backpressure_from_a_bounded_writer()
    {
        var sink = Channel.CreateBounded<int>(1);
        Expose("sink", sink.Writer);
        await Run("(define c (chan 10)) (doseq (x '(1 2 3 4)) (offer! c x)) (to-writer c (sink))");
        await Task.Delay(200);
        Assert.Equal(1, sink.Reader.Count);
        // One is in the writer, one is held by the pump waiting for room, and two are still on the channel.
        Assert.Equal("2", await Run("(get (chan-info c) :count)"));
    }

    [Fact]
    public async Task to_writer_closes_the_channel_when_the_writer_refuses()
    {
        var sink = Channel.CreateUnbounded<int>();
        sink.Writer.Complete();
        Expose("sink", sink.Writer);
        await Run("(define c (chan 1)) (to-writer c (sink)) (offer! c 1)");
        await Task.Delay(200);
        Assert.Equal("true", await Run("(get (chan-info c) :closed?)"));
    }

    [Fact]
    public async Task from_writer_makes_a_channel_that_feeds_the_writer()
    {
        var sink = Channel.CreateUnbounded<string>();
        Expose("sink", sink.Writer);
        await Run("(define c (from-writer (sink) 1)) (await (chan-put c \"x\")) (close! c)");
        Assert.Equal("x", await sink.Reader.ReadAsync().AsTask().WaitAsync(Limit));
        await sink.Reader.Completion.WaitAsync(Limit);
    }

    // ---- async sequences

    private static async IAsyncEnumerable<int> Numbers(int count, bool fail = false)
    {
        for (var i = 1; i <= count; i++)
        {
            await Task.Yield();
            yield return i;
        }
        if (fail) throw new InvalidOperationException("sequence broke");
    }

    [Fact]
    public async Task from_async_seq_pumps_a_sequence_into_a_channel()
    {
        Expose("seq", Numbers(3));
        Assert.Equal("(1 2 3 nil)", await Run("(define c (from-async-seq (seq))) (list (await (chan-take c)) (await (chan-take c)) (await (chan-take c)) (await (chan-take c)))"));
    }

    [Fact]
    public async Task from_async_seq_closes_with_the_error_of_a_failing_sequence()
    {
        Expose("seq", Numbers(1, fail: true));
        await Run("(define c (from-async-seq (seq)))");
        Assert.Equal("1", await Run("(await (chan-take c))"));
        var thrown = await Fails<InvalidOperationException>("(await (chan-take c))");
        Assert.Equal("sequence broke", thrown.Message);
    }

    [Fact]
    public async Task Closing_the_channel_stops_the_enumeration()
    {
        var disposed = new TaskCompletionSource();
        async IAsyncEnumerable<int> Forever([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
        {
            try { for (var i = 0; ; i++) { await Task.Delay(1, token); yield return i; } }
            finally { disposed.SetResult(); }
        }
        Expose("seq", Forever());
        await Run("(define c (from-async-seq (seq))) (await (chan-take c)) (close! c)");
        await disposed.Task.WaitAsync(Limit);
    }

    [Fact]
    public async Task A_channel_is_an_async_enumerable()
    {
        var seq = await Get<IAsyncEnumerable<object>>("(->async-seq (to-chan '(1 2 3)))");
        var all = new List<object>();
        await foreach (var item in seq) all.Add(item);
        Assert.Equal([1L, 2L, 3L], all);
    }

    [Fact]
    public async Task An_async_enumeration_of_a_channel_throws_its_error_and_can_be_cancelled()
    {
        var seq = await Get<IAsyncEnumerable<object>>("(define c (chan 1)) (offer! c 1) (close! c \"end\") (->async-seq c)");
        await Assert.ThrowsAsync<InvalidOperationException>(async () => { await foreach (var _ in seq) { } });

        var open = await Get<IAsyncEnumerable<object>>("(->async-seq (chan))");
        using var cancel = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in open.WithCancellation(cancel.Token)) { }
        });
    }

    // ---- tokens

    [Fact]
    public async Task chan_token_is_cancelled_when_the_channel_closes()
    {
        var token = await Get<CancellationToken>("(define c (chan)) (chan-token c)");
        Assert.False(token.IsCancellationRequested);
        await Run("(close! c)");
        await Task.Delay(50);
        Assert.True(token.IsCancellationRequested);
        Assert.True(await Get<CancellationToken>("(chan-token c)") is { IsCancellationRequested: true });
    }

    [Fact]
    public async Task chan_from_token_closes_when_the_token_is_cancelled()
    {
        using var source = new CancellationTokenSource();
        Expose("tok", source.Token);
        await Run("(define c (chan-from-token (tok)))");
        var taking = Run("(await (chan-take c))");
        Assert.False(taking.IsCompleted);
        source.Cancel();
        Assert.Equal("nil", await taking);
        using var already = new CancellationTokenSource();
        already.Cancel();
        Expose("done", already.Token);
        Assert.Equal("true", await Run("(get (chan-info (chan-from-token (done))) :closed?)"));
    }

    [Fact]
    public async Task A_pending_take_or_put_can_be_cancelled_with_a_token()
    {
        using var source = new CancellationTokenSource();
        Expose("tok", source.Token);
        await Run("(define c (chan)) (define t (chan-take c (tok))) (define p (chan-put (chan) 1 (tok)))");
        source.Cancel();
        await Fails<OperationCanceledException>("(await t)");
        await Fails<OperationCanceledException>("(await p)");
        Assert.Equal("0", await Run("(get (chan-info c) :pending-takes)"));
    }

    // ---- disposal

    [Fact]
    public async Task Disposing_the_evaluator_closes_the_channels_its_pumps_feed()
    {
        using var evaluator = new Evaluator();
        var source = Channel.CreateUnbounded<int>();
        evaluator.Define("src", _ => new DotNetObject(source.Reader));
        var ch = Evaluator.ChanOf(await evaluator.EvalAllAsync("(from-reader (src))"))!;
        evaluator.Dispose();
        await ch.Closed.WaitAsync(Limit);
    }

    [Fact]
    public async Task Pumps_stop_when_the_evaluator_is_disposed()
    {
        using var evaluator = new Evaluator();
        var source = Channel.CreateUnbounded<int>();
        evaluator.Define("src", _ => new DotNetObject(source.Reader));
        await evaluator.EvalAllAsync("(define c (from-reader (src)))");
        await source.Writer.WriteAsync(1);
        evaluator.Dispose();
        await Task.Delay(100);
        await source.Writer.WriteAsync(2);
        await Task.Delay(100);
        Assert.Equal(1, source.Reader.Count);
    }
}
