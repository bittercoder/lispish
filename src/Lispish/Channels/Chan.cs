using System.Runtime.ExceptionServices;

namespace Lispish;

/// <summary>What a channel does with a put that finds no taker waiting.</summary>
public enum ChanBufferKind
{
    /// <summary>No buffer: a put waits for a take, and the value is handed over directly.</summary>
    Rendezvous,
    /// <summary>A buffer of a set size: a put waits while it is full.</summary>
    Fixed,
    /// <summary>A buffer of a set size: a put to a full buffer completes at once, and the new value is dropped.</summary>
    Dropping,
    /// <summary>A buffer of a set size: a put to a full buffer completes at once, and the oldest value is dropped.</summary>
    Sliding,
    /// <summary>Holds the first value put, for ever: every take (waiting or later) gives it, and later puts are accepted and forgotten. Once the channel is closed a put is refused, as on any channel.</summary>
    Promise,
}

/// <summary>A consistent reading of a channel's counters, taken under its lock.</summary>
/// <param name="Kind">The buffer policy.</param>
/// <param name="Capacity">How many values the buffer holds; 0 for a rendezvous channel.</param>
/// <param name="Count">How many values are buffered now.</param>
/// <param name="PendingPuts">How many puts are waiting.</param>
/// <param name="PendingTakes">How many takes are waiting.</param>
/// <param name="IsClosed">Whether the channel has been closed.</param>
/// <param name="Error">The error the channel was closed with, if any.</param>
/// <param name="TotalIn">How many puts have been accepted; so TotalIn - TotalOut - TotalDropped is Count.</param>
/// <param name="TotalOut">How many values have been taken.</param>
/// <param name="TotalDropped">How many values were thrown away: by a dropping or sliding buffer, or counted by <see cref="Chan.CountDropped"/>.</param>
public sealed record ChanSnapshot(
    ChanBufferKind Kind, int Capacity, int Count, int PendingPuts, int PendingTakes, bool IsClosed, Exception? Error,
    long TotalIn, long TotalOut, long TotalDropped);

/// <summary>
/// A channel of values between concurrent producers and consumers, on the model of core.async. It never holds null: a take
/// that gets null means the channel is closed and drained. Operations are fair (first come, first served), and many threads
/// may use a channel at once. No continuation runs while the channel holds its lock, so none can deadlock it.
/// </summary>
/// <remarks>
/// A handler's <c>Complete</c> must not throw: it runs after the channel's state has changed, so a throw cannot undo anything. If
/// one does, the other completions still run and the first exception is rethrown by the call that caused them.
/// The <c>Register</c> methods let one operation be offered to several channels at once, as <c>select</c> does: the handlers
/// share a <see cref="ChanCommit"/>, and the channels between them complete only one.
/// </remarks>
public sealed class Chan
{
    /// <summary>How many puts or takes may wait on a channel unless it is made with another limit.</summary>
    public const int DefaultMaxPending = 1024;

    private readonly object _lock = new();
    private readonly Queue<object> _buffer = new();
    private readonly LinkedList<ChanPutHandler> _puts = new();
    private readonly LinkedList<ChanTakeHandler> _takes = new();
    private bool _closed;
    private Exception? _error;
    private long _totalIn, _totalOut, _totalDropped;
    private readonly TaskCompletionSource _closedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _drainedSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private LinkedList<TaskCompletionSource<bool>>? _roomWaiters;

    private Chan(ChanBufferKind kind, int capacity, int maxPending)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPending);
        if (kind != ChanBufferKind.Rendezvous) ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Kind = kind;
        Capacity = capacity;
        MaxPending = maxPending;
    }

    /// <summary>
    /// A channel that is delivered one value, which every take gives, before and after it arrives. Its buffer holds that value,
    /// so Count is 1 once it is there; TotalOut counts every take, so TotalIn - TotalOut - TotalDropped is not Count here.
    /// </summary>
    public static Chan Promise(int maxPending = DefaultMaxPending) => new(ChanBufferKind.Promise, 1, maxPending);

    /// <summary>A channel with no buffer: each put waits for a take.</summary>
    public static Chan Rendezvous(int maxPending = DefaultMaxPending) => new(ChanBufferKind.Rendezvous, 0, maxPending);

    /// <summary>A channel whose puts wait while <paramref name="capacity"/> values are buffered.</summary>
    public static Chan Fixed(int capacity, int maxPending = DefaultMaxPending) => new(ChanBufferKind.Fixed, capacity, maxPending);

    /// <summary>A channel that drops a new value when <paramref name="capacity"/> values are buffered.</summary>
    public static Chan Dropping(int capacity, int maxPending = DefaultMaxPending) => new(ChanBufferKind.Dropping, capacity, maxPending);

    /// <summary>A channel that drops its oldest value when <paramref name="capacity"/> values are buffered.</summary>
    public static Chan Sliding(int capacity, int maxPending = DefaultMaxPending) => new(ChanBufferKind.Sliding, capacity, maxPending);

    /// <summary>What a put does when no taker is waiting.</summary>
    public ChanBufferKind Kind { get; }

    /// <summary>How many values the buffer holds; 0 for a rendezvous channel.</summary>
    public int Capacity { get; }

    /// <summary>How many puts, and how many takes, may wait at once; beyond that an operation throws <see cref="ChanPendingLimitException"/>.</summary>
    public int MaxPending { get; }

    private int _count, _pendingPuts, _pendingTakes;

    /// <summary>How many values are buffered.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>How many puts are waiting.</summary>
    public int PendingPuts => Volatile.Read(ref _pendingPuts);

    /// <summary>How many takes are waiting.</summary>
    public int PendingTakes => Volatile.Read(ref _pendingTakes);

    /// <summary>Whether the channel has been closed.</summary>
    public bool IsClosed { get { lock (_lock) return _closed; } }

    /// <summary>A task that completes when the channel is closed. It never faults; the error is <see cref="Error"/>.</summary>
    public Task Closed => _closedSource.Task;

    /// <summary>A task that completes when the channel is closed and no value is left to take. It never faults.</summary>
    public Task Drained => _drainedSource.Task;

    /// <summary>The error the channel was closed with, or null.</summary>
    public Exception? Error { get { lock (_lock) return _error; } }

    /// <summary>How many puts have been accepted: buffered, handed to a taker, or (for a dropping buffer) dropped on arrival.</summary>
    public long TotalIn { get { lock (_lock) return _totalIn; } }

    /// <summary>How many values have been taken.</summary>
    public long TotalOut { get { lock (_lock) return _totalOut; } }

    /// <summary>How many values were thrown away: by a dropping or sliding buffer, or counted by <see cref="CountDropped"/>.</summary>
    public long TotalDropped { get { lock (_lock) return _totalDropped; } }

    /// <summary>
    /// Counts a value that was meant for this channel and thrown away, such as one a stage could not put because the channel was
    /// closed. It adds to both TotalIn and TotalDropped, as a value a dropping buffer throws away does.
    /// </summary>
    public void CountDropped()
    {
        lock (_lock)
        {
            _totalIn++;
            _totalDropped++;
        }
    }

    /// <summary>A consistent reading of all the counters.</summary>
    public ChanSnapshot Snapshot()
    {
        lock (_lock)
            return new ChanSnapshot(Kind, Capacity, _buffer.Count, _puts.Count, _takes.Count, _closed, _error,
                _totalIn, _totalOut, _totalDropped);
    }

    // ---- awaitable operations ----

    /// <summary>
    /// Puts a value, waiting while the buffer is full (or for a taker, with no buffer). The result is false if the channel is
    /// closed. Throws <see cref="ChanPendingLimitException"/> if too many puts are already waiting. If the token is cancelled
    /// while the put waits, the put is withdrawn and the task is cancelled.
    /// </summary>
    public ValueTask<bool> PutAsync(object value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        var handler = new TaskPut(value);
        Register(handler, cancellationToken, handler.Source);
        return new ValueTask<bool>(handler.Source.Task);
    }

    /// <summary>
    /// Takes a value, waiting for one. The result is null once the channel is closed and drained, and the task faults with the
    /// error if it was closed with one. Throws <see cref="ChanPendingLimitException"/> if too many takes are already waiting.
    /// If the token is cancelled while the take waits, the take is withdrawn and the task is cancelled.
    /// </summary>
    public ValueTask<object?> TakeAsync(CancellationToken cancellationToken = default)
    {
        var handler = new TaskTake();
        Register(handler, cancellationToken, handler.Source);
        return new ValueTask<object?>(handler.Source.Task);
    }

    private void Register(ChanPutHandler handler, CancellationToken token, TaskCompletionSource<bool> source)
    {
        var parked = RegisterPut(handler);
        if (parked && token.CanBeCanceled)
            Watch(token, () => Withdraw(handler.Commit, () => Unregister(handler), source), source.Task);
    }

    private void Register(ChanTakeHandler handler, CancellationToken token, TaskCompletionSource<object?> source)
    {
        var parked = RegisterTake(handler);
        if (parked && token.CanBeCanceled)
            Watch(token, () => Withdraw(handler.Commit, () => Unregister(handler), source), source.Task);
    }

    // The registration with the token is dropped as soon as the operation ends, so a token that lives long keeps nothing.
    private static void Watch(CancellationToken token, Action onCancel, Task task)
    {
        var registration = token.Register(onCancel, useSynchronizationContext: false);
        task.ContinueWith(static (_, r) => ((CancellationTokenRegistration)r!).Dispose(), registration,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static void Withdraw<T>(ChanCommit commit, Action unregister, TaskCompletionSource<T> source)
    {
        // Losing the claim means the operation is being completed, and will say so itself.
        if (!commit.TryClaim()) return;
        unregister();
        source.TrySetCanceled();
    }

    /// <summary>
    /// Waits until a put could be accepted without waiting, and says so, or false if the channel is closed. For a channel with
    /// no buffer that is when a take is waiting. It promises nothing: another put may take the room first.
    /// </summary>
    public Task<bool> WaitForRoomAsync(CancellationToken cancellationToken = default)
    {
        TaskCompletionSource<bool> source;
        LinkedListNode<TaskCompletionSource<bool>> node;
        lock (_lock)
        {
            if (_closed) return Task.FromResult(false);
            if (HasRoom()) return Task.FromResult(true);
            if (cancellationToken.IsCancellationRequested) return Task.FromCanceled<bool>(cancellationToken);
            source = new(TaskCreationOptions.RunContinuationsAsynchronously);
            node = (_roomWaiters ??= new()).AddLast(source);
        }
        if (cancellationToken.CanBeCanceled)
            Watch(cancellationToken, () =>
            {
                lock (_lock) if (node.List is not null) node.List.Remove(node);
                source.TrySetCanceled(cancellationToken);
            }, source.Task);
        return source.Task;
    }

    // Whether a put would be accepted at once. Called with the lock held.
    private bool HasRoom()
    {
        if (Kind != ChanBufferKind.Rendezvous) return _buffer.Count < Capacity || Kind != ChanBufferKind.Fixed;
        foreach (var take in _takes)
            if (take.Commit.IsActive) return true;
        return false;
    }

    // Called with the lock held: the waiters to tell that there is room, if there is.
    private List<TaskCompletionSource<bool>>? TakeRoomWaiters()
    {
        if (_roomWaiters is not { Count: > 0 } waiters || !HasRoom()) return null;
        var list = waiters.ToList();
        waiters.Clear();
        return list;
    }

    // ---- non-blocking operations ----

    /// <summary>Offers a value without waiting. False if the channel is closed, or full, or has no taker waiting (for a rendezvous channel).</summary>
    public bool TryPut(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var handler = new ProbePut(value);
        return Put(handler, park: false) == Outcome.Done && handler.Accepted;
    }

    /// <summary>Takes a value without waiting. The status says whether one was taken, there is none yet, or the channel is finished.</summary>
    public ChanTakeStatus TryTake(out object? value)
    {
        var handler = new ProbeTake();
        Take(handler, park: false);
        value = handler.Result.Value;
        return handler.Result.Status;
    }

    // ---- the handler protocol ----

    /// <summary>
    /// Offers a put that completes through <paramref name="handler"/>. Returns true if it is now waiting on this channel (so
    /// it may be completed later, or withdrawn with <see cref="Unregister(ChanPutHandler)"/>), and false if it was settled
    /// before returning: <see cref="ChanPutHandler.Complete"/> has then been called, unless the handler's commit was already
    /// claimed, in which case nothing happened at all.
    /// </summary>
    public bool RegisterPut(ChanPutHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Put(handler, park: true) == Outcome.Parked;
    }

    /// <summary>The same for a take: true if it is waiting, false if it was settled (or its commit was already claimed).</summary>
    public bool RegisterTake(ChanTakeHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Take(handler, park: true) == Outcome.Parked;
    }

    /// <summary>Removes a waiting put, as when its choice was won elsewhere. Does nothing if it is not waiting.</summary>
    public void Unregister(ChanPutHandler handler)
    {
        lock (_lock)
            { _puts.Remove(handler); Sync(); }
    }

    /// <summary>Removes a waiting take, as when its choice was won elsewhere. Does nothing if it is not waiting.</summary>
    public void Unregister(ChanTakeHandler handler)
    {
        lock (_lock)
            { _takes.Remove(handler); Sync(); }
    }

    // Publishes the sizes for the lock-free counters; called before the lock is let go.
    private void Sync()
    {
        Volatile.Write(ref _count, _buffer.Count);
        Volatile.Write(ref _pendingPuts, _puts.Count);
        Volatile.Write(ref _pendingTakes, _takes.Count);
    }

    private enum Outcome { Done, Parked }

    // What is to be completed once the lock is let go.
    private struct Outbox
    {
        private List<(ChanPutHandler? Put, bool Accepted, ChanTakeHandler? Take, ChanTakeResult Result)>? _items;

        public void Add(ChanPutHandler put, bool accepted) => (_items ??= []).Add((put, accepted, null, default));
        public void Add(ChanTakeHandler take, ChanTakeResult result) => (_items ??= []).Add((null, false, take, result));

        public readonly void Run()
        {
            if (_items is null) return;
            ExceptionDispatchInfo? first = null;
            foreach (var (put, accepted, take, result) in _items)
            {
                try
                {
                    if (put is not null) put.Complete(accepted);
                    else take!.Complete(result);
                }
                catch (Exception e) { first ??= ExceptionDispatchInfo.Capture(e); }
            }
            first?.Throw();
        }
    }

    private Outcome Put(ChanPutHandler put, bool park)
    {
        var outbox = new Outbox();
        Outcome outcome;
        try
        {
            lock (_lock) try { outcome = PutLocked(put, park, ref outbox); } finally { Sync(); }
        }
        finally { outbox.Run(); }
        return outcome;
    }

    private Outcome PutLocked(ChanPutHandler put, bool park, ref Outbox outbox)
    {
        if (!put.Commit.IsActive) return Outcome.Done;
        if (_closed)
        {
            if (put.Commit.TryClaim()) outbox.Add(put, false);
            return Outcome.Done;
        }

        if (Kind == ChanBufferKind.Promise) return PutPromise(put, ref outbox);

        // A taker waiting means the buffer is empty: hand the value straight over.
        for (var node = _takes.First; node is not null;)
        {
            var next = node.Next;
            var take = node.Value;
            if (!take.Commit.IsActive) _takes.Remove(node);
            else if (!ReferenceEquals(take.Commit, put.Commit))
            {
                var claim = ChanCommit.TryClaimBoth(put.Commit, take.Commit);
                if (claim == PairClaim.FirstDead) return Outcome.Done;
                if (claim == PairClaim.Both)
                {
                    _takes.Remove(node);
                    _totalIn++;
                    _totalOut++;
                    outbox.Add(take, new ChanTakeResult(ChanTakeStatus.Taken, put.Value));
                    outbox.Add(put, true);
                    return Outcome.Done;
                }
                _takes.Remove(node);
            }
            node = next;
        }
        if (_buffer.Count < Capacity)
        {
            if (!put.Commit.TryClaim()) return Outcome.Done;
            _buffer.Enqueue(put.Value);
            _totalIn++;
            outbox.Add(put, true);
            return Outcome.Done;
        }
        if (Kind is ChanBufferKind.Dropping or ChanBufferKind.Sliding)
        {
            if (!put.Commit.TryClaim()) return Outcome.Done;
            _totalDropped++;
            _totalIn++;
            if (Kind == ChanBufferKind.Sliding)
            {
                _buffer.Dequeue();
                _buffer.Enqueue(put.Value);
            }
            outbox.Add(put, true);
            return Outcome.Done;
        }

        if (!park)
        {
            if (put.Commit.TryClaim()) outbox.Add(put, false);
            return Outcome.Done;
        }
        PurgeDead(_puts, static p => !p.Commit.IsActive);
        if (_puts.Count >= MaxPending) throw new ChanPendingLimitException(MaxPending, "puts");
        _puts.AddLast(put);
        return Outcome.Parked;
    }

    private Outcome PutPromise(ChanPutHandler put, ref Outbox outbox)
    {
        if (!put.Commit.TryClaim()) return Outcome.Done;
        _totalIn++;
        if (_buffer.Count > 0)
        {
            _totalDropped++;
            outbox.Add(put, true);
            return Outcome.Done;
        }
        _buffer.Enqueue(put.Value);
        foreach (var take in _takes)
            if (take.Commit.TryClaim())
            {
                _totalOut++;
                outbox.Add(take, new ChanTakeResult(ChanTakeStatus.Taken, put.Value));
            }
        _takes.Clear();
        outbox.Add(put, true);
        return Outcome.Done;
    }

    private Outcome Take(ChanTakeHandler take, bool park)
    {
        var outbox = new Outbox();
        Outcome outcome;
        List<TaskCompletionSource<bool>>? waiters;
        try
        {
            lock (_lock)
            {
                try { outcome = TakeLocked(take, park, ref outbox); } finally { Sync(); }
                waiters = TakeRoomWaiters();
            }
        }
        finally { outbox.Run(); }
        if (waiters is not null) foreach (var waiter in waiters) waiter.TrySetResult(true);
        return outcome;
    }

    private Outcome TakeLocked(ChanTakeHandler take, bool park, ref Outbox outbox)
    {
        if (!take.Commit.IsActive) return Outcome.Done;

        if (Kind == ChanBufferKind.Promise && _buffer.Count > 0)
        {
            if (!take.Commit.TryClaim()) return Outcome.Done;
            _totalOut++;
            outbox.Add(take, new ChanTakeResult(ChanTakeStatus.Taken, _buffer.Peek()));
            return Outcome.Done;
        }

        if (_buffer.Count > 0)
        {
            if (!take.Commit.TryClaim()) return Outcome.Done;
            var value = _buffer.Dequeue();
            _totalOut++;
            // Room has been made: the longest-waiting put moves into the buffer.
            for (var node = _puts.First; node is not null;)
            {
                var next = node.Next;
                var put = node.Value;
                _puts.Remove(node);
                if (put.Commit.TryClaim())
                {
                    _buffer.Enqueue(put.Value);
                    _totalIn++;
                    outbox.Add(put, true);
                    break;
                }
                node = next;
            }
            outbox.Add(take, new ChanTakeResult(ChanTakeStatus.Taken, value));
            if (_closed && _buffer.Count == 0) _drainedSource.TrySetResult();
            return Outcome.Done;
        }

        // No buffered value: a put that is waiting can only be a rendezvous one.
        for (var node = _puts.First; node is not null;)
        {
            var next = node.Next;
            var put = node.Value;
            if (!put.Commit.IsActive) _puts.Remove(node);
            else if (!ReferenceEquals(put.Commit, take.Commit))
            {
                var claim = ChanCommit.TryClaimBoth(take.Commit, put.Commit);
                if (claim == PairClaim.FirstDead) return Outcome.Done;
                _puts.Remove(node);
                if (claim == PairClaim.Both)
                {
                            _totalIn++;
                    _totalOut++;
                    outbox.Add(put, true);
                    outbox.Add(take, new ChanTakeResult(ChanTakeStatus.Taken, put.Value));
                    return Outcome.Done;
                }
            }
            node = next;
        }
        if (_closed)
        {
            if (take.Commit.TryClaim()) outbox.Add(take, Finished());
            return Outcome.Done;
        }
        if (!park)
        {
            if (take.Commit.TryClaim()) outbox.Add(take, new ChanTakeResult(ChanTakeStatus.Empty));
            return Outcome.Done;
        }
        PurgeDead(_takes, static t => !t.Commit.IsActive);
        if (_takes.Count >= MaxPending) throw new ChanPendingLimitException(MaxPending, "takes");
        _takes.AddLast(take);
        return Outcome.Parked;
    }

    private ChanTakeResult Finished() =>
        _error is null ? new ChanTakeResult(ChanTakeStatus.Closed) : new ChanTakeResult(ChanTakeStatus.Faulted, Error: _error);

    private static void PurgeDead<T>(LinkedList<T> list, Func<T, bool> isDead)
    {
        for (var node = list.First; node is not null;)
        {
            var next = node.Next;
            if (isDead(node.Value)) list.Remove(node);
            node = next;
        }
    }

    // ---- closing ----

    /// <summary>
    /// Closes the channel. Later puts are refused, values already buffered can still be taken, waiting puts get false and waiting
    /// takes get a closed result (or the <paramref name="error"/>, which a taker that finds the channel drained is also given).
    /// Returns false, changing nothing, if the channel was already closed.
    /// </summary>
    public bool Close(Exception? error = null)
    {
        var outbox = new Outbox();
        List<TaskCompletionSource<bool>>? waiters = null;
        try
        {
            lock (_lock)
            {
                if (_closed) return false;
                _closed = true;
                _error = error;
                if (_roomWaiters is { Count: > 0 }) { waiters = _roomWaiters.ToList(); _roomWaiters.Clear(); }
                foreach (var put in _puts)
                    if (put.Commit.TryClaim()) outbox.Add(put, false);
                _puts.Clear();
                // A taker waiting means the buffer is empty, so these have nothing left to find.
                foreach (var take in _takes)
                    if (take.Commit.TryClaim()) outbox.Add(take, Finished());
                _takes.Clear();
                Sync();
                if (_buffer.Count == 0) _drainedSource.TrySetResult();
                return true;
            }
        }
        finally
        {
            try { outbox.Run(); }
            finally
            {
                if (waiters is not null) foreach (var waiter in waiters) waiter.TrySetResult(false);
                _closedSource.TrySetResult();
            }
        }
    }

    // ---- handlers behind the awaitable and non-blocking operations ----

    private sealed class TaskPut(object value) : ChanPutHandler(new ChanCommit(), value)
    {
        public readonly TaskCompletionSource<bool> Source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Complete(bool accepted) => Source.TrySetResult(accepted);
    }

    private sealed class TaskTake() : ChanTakeHandler(new ChanCommit())
    {
        public readonly TaskCompletionSource<object?> Source = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Complete(ChanTakeResult result)
        {
            if (result.Status == ChanTakeStatus.Faulted) Source.TrySetException(result.Error!);
            else Source.TrySetResult(result.Value);
        }
    }

    private sealed class ProbePut(object value) : ChanPutHandler(new ChanCommit(), value)
    {
        public bool Accepted;
        public override void Complete(bool accepted) => Accepted = accepted;
    }

    private sealed class ProbeTake() : ChanTakeHandler(new ChanCommit())
    {
        public ChanTakeResult Result;
        public override void Complete(ChanTakeResult result) => Result = result;
    }
}
