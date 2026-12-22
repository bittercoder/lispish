using System.Reflection;
using System.Threading.Channels;

namespace Lispish;

/// <summary>
/// Adapters between <see cref="Chan"/> and the .NET channel types: <see cref="ChannelReader{T}"/>,
/// <see cref="ChannelWriter{T}"/>, <see cref="IAsyncEnumerable{T}"/> and <see cref="CancellationToken"/>. The values on a Lispish
/// channel are converted as they cross: a .NET value becomes its Lispish value, and a Lispish value its natural .NET one.
/// </summary>
/// <remarks>
/// A pump runs as a task for as long as its source gives values, and stops when the channel it feeds is closed or the
/// <c>lifetime</c> token it is given is cancelled, which an evaluator does when it is disposed. A pump keeps no static state.
/// </remarks>
public static class ChanAdapters
{
    /// <summary>A reader of the channel: its items are the values taken, as .NET values.</summary>
    public static ChannelReader<object> Reader(Chan chan) => new ChanReader(chan);

    /// <summary>A writer to the channel.</summary>
    public static ChannelWriter<object> Writer(Chan chan) => new ChanWriter(chan);

    /// <summary>The values taken from the channel, as .NET values, until it is closed and drained (or throws the error it was closed with).</summary>
    public static IAsyncEnumerable<object> AsyncSeq(Chan chan) => new ChanAsyncSeq(chan);

    /// <summary>A token that is cancelled when the channel closes.</summary>
    public static CancellationToken TokenOf(Chan chan)
    {
        if (chan.Closed.IsCompleted) return new CancellationToken(true);
        var source = new CancellationTokenSource();
        chan.Closed.ContinueWith(static (_, s) => ((CancellationTokenSource)s!).Cancel(), source,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return source.Token;
    }

    /// <summary>A channel with no buffer that closes when the token is cancelled.</summary>
    public static Chan FromToken(CancellationToken token)
    {
        var chan = Chan.Rendezvous();
        if (!token.CanBeCanceled) return chan;
        var registration = token.Register(static c => ((Chan)c!).Close(), chan);
        chan.Closed.ContinueWith(static (_, r) => ((CancellationTokenRegistration)r!).Dispose(), registration,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return chan;
    }

    /// <summary>
    /// Feeds the channel from a <c>ChannelReader&lt;T&gt;</c>, and closes it when the reader completes (with the error if it faulted).
    /// The task ends when the pump does.
    /// </summary>
    public static Task PumpFromReader(object reader, Chan chan, CancellationToken lifetime) =>
        Call(nameof(FromReaderAsync), reader, typeof(ChannelReader<>), chan, lifetime);

    /// <summary>Feeds the channel from an <c>IAsyncEnumerable&lt;T&gt;</c>.</summary>
    public static Task PumpFromAsyncSeq(object sequence, Chan chan, CancellationToken lifetime) =>
        Call(nameof(FromSeqAsync), sequence, typeof(IAsyncEnumerable<>), chan, lifetime);

    /// <summary>
    /// Writes what is taken from the channel to a <c>ChannelWriter&lt;T&gt;</c>. When the channel is closed and drained the writer is
    /// completed (with the error, if there is one) unless <paramref name="keepOpen"/>. If the writer refuses an item the channel is
    /// closed with the error, so that producers stop.
    /// </summary>
    public static Task PumpToWriter(Chan chan, object writer, bool keepOpen, CancellationToken lifetime)
    {
        var type = FindGeneric(writer.GetType(), typeof(ChannelWriter<>))
            ?? throw new ArgumentException($"expected a ChannelWriter, got {writer.GetType()}");
        var method = typeof(ChanAdapters).GetMethod(nameof(ToWriterAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type.GetGenericArguments()[0]);
        return (Task)method.Invoke(null, [chan, writer, keepOpen, lifetime])!;
    }

    private static Task Call(string name, object source, Type definition, Chan chan, CancellationToken lifetime)
    {
        var type = FindGeneric(source.GetType(), definition)
            ?? throw new ArgumentException($"expected a {definition.Name.Split('`')[0]}, got {source.GetType()}");
        var method = typeof(ChanAdapters).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type.GetGenericArguments()[0]);
        return (Task)method.Invoke(null, [source, chan, lifetime])!;
    }

    private static Type? FindGeneric(Type type, Type definition)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == definition) return t;
        return type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition);
    }

    private static object Item<T>(T item) =>
        item is null ? throw new InvalidOperationException("a null item cannot be put on a channel") : DotNet.ToLispish(item);

    // The pump stops, and the channel is left open, if the lifetime ends; it stops and closes the channel if the channel is closed.
    private static CancellationTokenSource Linked(Chan chan, CancellationToken lifetime)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        chan.Closed.ContinueWith(static (_, s) => { try { ((CancellationTokenSource)s!).Cancel(); } catch (ObjectDisposedException) { } },
            source, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return source;
    }

    private static async Task FromReaderAsync<T>(ChannelReader<T> reader, Chan chan, CancellationToken lifetime)
    {
        using var stop = Linked(chan, lifetime);
        try
        {
            while (await reader.WaitToReadAsync(stop.Token).ConfigureAwait(false))
                while (reader.TryRead(out var item))
                    if (!await chan.PutAsync(Item(item), stop.Token).ConfigureAwait(false)) return;
            chan.Close();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { chan.Close(); }
        catch (Exception e) { chan.Close(e); }
    }

    private static async Task FromSeqAsync<T>(IAsyncEnumerable<T> sequence, Chan chan, CancellationToken lifetime)
    {
        using var stop = Linked(chan, lifetime);
        try
        {
            await foreach (var item in sequence.WithCancellation(stop.Token).ConfigureAwait(false))
                if (!await chan.PutAsync(Item(item), stop.Token).ConfigureAwait(false)) return;
            chan.Close();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { chan.Close(); }
        catch (Exception e) { chan.Close(e); }
    }

    private static async Task ToWriterAsync<T>(Chan chan, ChannelWriter<T> writer, bool keepOpen, CancellationToken lifetime)
    {
        try
        {
            while (true)
            {
                var value = await chan.TakeAsync(lifetime).ConfigureAwait(false);
                if (value is null) break;
                if (!DotNet.TryCast((SExprBase)value, typeof(T), out var item) || item is not T typed)
                    throw new InvalidCastException($"{((SExprBase)value).ToSyntax()} cannot be written as {typeof(T)}");
                await writer.WriteAsync(typed, lifetime).ConfigureAwait(false);
            }
            if (!keepOpen) writer.TryComplete();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception e)
        {
            // The channel failed (the error is ours to pass on), or the writer did (the channel must stop its producers).
            if (chan.Error is not null && ReferenceEquals(chan.Error, e)) { if (!keepOpen) writer.TryComplete(e); }
            else chan.Close(e);
        }
    }

    // ---- the reader ----

    private sealed class ChanReader : ChannelReader<object>
    {
        private readonly Chan _chan;
        private readonly object _gate = new();
        private Task<object?>? _lookahead; // a take that is waiting on behalf of WaitToReadAsync
        private CancellationTokenSource? _lookaheadStop;
        private int _waiters; // how many WaitToReadAsync calls are waiting on the lookahead
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ChanReader(Chan chan)
        {
            if (chan.Kind == ChanBufferKind.Promise)
                throw new ArgumentException("a promise channel never drains, so it has no reader");
            _chan = chan;
            chan.Closed.ContinueWith(_ => CheckDone(), TaskScheduler.Default);
        }

        public override bool CanCount => true;
        public override int Count => _chan.Count + (_lookahead is { IsCompletedSuccessfully: true, Result: not null } ? 1 : 0);

        public override Task Completion => _completion.Task;

        // Done once the channel is closed and nothing is left, neither in it nor in a lookahead.
        private void CheckDone()
        {
            lock (_gate)
            {
                if (_lookahead is { IsCompletedSuccessfully: true, Result: not null } || _lookahead is { IsCompleted: false }) return;
                if (!_chan.IsClosed || _chan.Count > 0) return;
            }
            if (_chan.Error is { } error) _completion.TrySetException(error);
            else _completion.TrySetResult();
        }

        public override bool TryRead([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out object item)
        {
            lock (_gate)
            {
                if (_lookahead is { } look)
                {
                    if (!look.IsCompleted) { item = null!; return false; }
                    _lookahead = null;
                    if (look.IsCompletedSuccessfully && look.Result is { } held)
                    {
                        item = DotNet.Natural((SExprBase)held)!;
                        CheckDone(); // the gate is re-entered, which a lock allows
                        return true;
                    }
                    // Finished, or faulted: the error comes from WaitToReadAsync, so the lookahead is kept for it.
                    _lookahead = look;
                    item = null!;
                    return false;
                }
            }

            var status = _chan.TryTake(out var value);
            if (status == ChanTakeStatus.Taken)
            {
                item = DotNet.Natural((SExprBase)value!)!;
                CheckDone();
                return true;
            }
            if (status != ChanTakeStatus.Empty) CheckDone();
            item = null!;
            return false;
        }

        public override ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default)
        {
            Task<object?> look;
            lock (_gate)
            {
                if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<bool>(cancellationToken);
                if (_lookahead is null)
                {
                    _lookaheadStop = new CancellationTokenSource();
                    _lookahead = _chan.TakeAsync(_lookaheadStop.Token).AsTask();
                }
                look = _lookahead;
                _waiters++;
            }
            return new ValueTask<bool>(Wait(look, cancellationToken));
        }

        private async Task<bool> Wait(Task<object?> look, CancellationToken token)
        {
            try
            {
                var value = await look.WaitAsync(token).ConfigureAwait(false);
                Leave(look, withdraw: false);
                if (value is not null) return true;
                CheckDone();
                return false;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Leave(look, withdraw: true);
                throw;
            }
            catch
            {
                Leave(look, withdraw: false);
                CheckDone();
                throw;
            }
        }

        // The last waiter to give up takes the lookahead off the channel, so that an abandoned reader holds no value back.
        private void Leave(Task<object?> look, bool withdraw)
        {
            lock (_gate)
            {
                if (--_waiters > 0 || !withdraw || !ReferenceEquals(_lookahead, look) || look.IsCompleted) return;
                _lookaheadStop!.Cancel();
                // A value may have arrived as it was withdrawn, and is then the reader's to give.
                if (look.IsCanceled) _lookahead = null;
            }
        }
    }

    // ---- the writer ----

    private sealed class ChanWriter(Chan chan) : ChannelWriter<object>
    {
        private static object Value(object item) =>
            item is null ? throw new ArgumentNullException(nameof(item), "a null item cannot be put on a channel") : DotNet.ToLispish(item);

        public override bool TryWrite(object item) => chan.TryPut(Value(item));

        /// <summary>
        /// Completes true when a write could be accepted at once (there is room in the buffer, or, for a channel with no buffer,
        /// a taker is waiting), and false when the channel is closed. Another writer may take the room first, so a following
        /// TryWrite can still fail.
        /// </summary>
        public override ValueTask<bool> WaitToWriteAsync(CancellationToken cancellationToken = default) =>
            new(chan.WaitForRoomAsync(cancellationToken));

        public override ValueTask WriteAsync(object item, CancellationToken cancellationToken = default)
        {
            var put = chan.PutAsync(Value(item), cancellationToken);
            return put.IsCompletedSuccessfully && put.Result ? default : new ValueTask(Finish(put));
        }

        private async Task Finish(ValueTask<bool> put)
        {
            if (!await put.ConfigureAwait(false)) throw new ChannelClosedException(chan.Error);
        }

        public override bool TryComplete(Exception? error = null) => chan.Close(error);
    }

    // ---- the sequence ----

    private sealed class ChanAsyncSeq(Chan chan) : IAsyncEnumerable<object>
    {
        public IAsyncEnumerator<object> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            new Enumerator(chan, cancellationToken);

        private sealed class Enumerator(Chan chan, CancellationToken token) : IAsyncEnumerator<object>
        {
            public object Current { get; private set; } = null!;

            public async ValueTask<bool> MoveNextAsync()
            {
                var value = await chan.TakeAsync(token).ConfigureAwait(false);
                if (value is null) return false;
                Current = DotNet.Natural((SExprBase)value)!;
                return true;
            }

            public ValueTask DisposeAsync() => default;
        }
    }
}
