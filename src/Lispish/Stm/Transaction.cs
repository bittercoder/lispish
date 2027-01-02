namespace Lispish;

// Thrown to abandon an attempt, because another transaction has changed what it read or because it called retry. It is
// a ControlTransfer so that a (catch System.Exception e ...) in the body does not take it.
internal sealed class TransactionConflict() : ControlTransfer("The transaction has to run again");

/// <summary>A tref that a commit changed, for telling its watches.</summary>
internal readonly record struct Committed(TRefCell Cell, SExprBase Old, SExprBase New);

// One attempt at a transaction, on the thread that runs it. It reads as of the moment it began, keeps what it writes to
// itself, and publishes all of that at once if nothing it depends on has been committed to since.
internal sealed class Transaction
{
    [ThreadStatic] private static Transaction? _current;

    // The last one this thread finished with, kept so that the next needn't allocate it and its collections again.
    [ThreadStatic] private static Transaction? _spare;

    // How many snapshot transactions are running. While any is, commits keep the values they replace.
    private static int _snapshots;

    // The trefs that have kept values, so that they can drop them when the last snapshot ends.
    private static readonly System.Collections.Concurrent.ConcurrentQueue<TRefCell> _keeping = new();

    // The most values that a tref keeps. A snapshot that needs an older one runs again.
    private const int History = 64;

    private bool _snapshot;

    // A transaction bigger than this isn't kept, as its collections would be.
    private const int SpareSize = 32;

    // Counts commits. A value is visible to a transaction that began after the commit that wrote it.
    private static long _commits;

    private long _began;
    private readonly HashSet<TRefCell> _reads = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TRefCell, SExprBase> _writes = new(ReferenceEqualityComparer.Instance);
    private Dictionary<TRefCell, List<Func<SExprBase, SExprBase>>>? _commutes;
    private Dictionary<TRefCell, SExprBase>? _staged;
    // The trefs that it has given a type, which they keep only if it commits.
    private Dictionary<TRefCell, KeptType>? _claims;
    private bool _conflicted;
    private SourcePosition? _retry;
    private List<Action>? _undo;
    private readonly List<TRefCell> _targets = [];

    public static Transaction? Current => _current;

    private Dictionary<SourcePosition, int>? _timed;
    private long? _wakeAt;

    /// <summary>
    /// When each time limit of the transaction runs out, in <see cref="Environment.TickCount64"/>. Kept from one attempt
    /// to the next, so that running again doesn't start a limit over.
    /// </summary>
    public Dictionary<TimeLimit, long>? Deadlines { get; private set; }

    // Where it is written and how often that has been reached, as another attempt may take other paths to it.
    internal readonly record struct TimeLimit(SourcePosition At, int Time);

    public TimeLimit NextLimit(SourcePosition at)
    {
        _timed ??= [];
        var time = _timed.GetValueOrDefault(at);
        _timed[at] = time + 1;
        return new(at, time);
    }

    /// <summary>
    /// True if the time limit has run out, starting it if it is new. If it hasn't, a retry wakes when it does.
    /// </summary>
    public bool Expired(TimeLimit limit, long milliseconds)
    {
        var now = System.Environment.TickCount64;
        Deadlines ??= [];
        if (!Deadlines.TryGetValue(limit, out var deadline)) Deadlines.Add(limit, deadline = now + milliseconds);
        if (now >= deadline) return true;
        if (_wakeAt is null || deadline < _wakeAt) _wakeAt = deadline;
        return false;
    }

    /// <summary>What to do once it has committed, in order. A transaction that runs again starts with none.</summary>
    public List<Action> Sends { get; } = [];

    public List<Action> AfterCommit { get; } = [];

    /// <summary>What it is running. Only the body may read and change trefs as it likes.</summary>
    public Phase Running { get; private set; }

    internal enum Phase { Body, Validator, Commute }

    private static Transaction Begin(bool snapshot, Dictionary<TimeLimit, long>? deadlines)
    {
        var transaction = _spare ?? new Transaction();
        _spare = null;
        // Counted before it begins, so that every commit it could miss knows to keep what it replaces.
        if (snapshot) Interlocked.Increment(ref _snapshots);
        transaction._snapshot = snapshot;
        transaction._began = Interlocked.Read(ref _commits);
        transaction.Deadlines = deadlines;
        return transaction;
    }

    /// <summary>Lets this thread's next transaction use this object. Nothing may hold on to it after this.</summary>
    public void Recycle()
    {
        if (_reads.Count > SpareSize || _writes.Count > SpareSize) return;
        _reads.Clear();
        _writes.Clear();
        _targets.Clear();
        Sends.Clear();
        AfterCommit.Clear();
        (_commutes, _staged, _claims, _undo, _timed, _retry, _wakeAt) = (null, null, null, null, null, null, null);
        (_conflicted, Deadlines, Running) = (false, null, Phase.Body);
        _spare = this;
    }

    /// <summary>
    /// Runs the body in new transactions until one commits or calls retry. The caller checks that there is none already.
    /// The validators are asked about each new value, and refuse the commit by throwing. A retry gives no result, and
    /// <c>Retried</c>: wait on the transaction's <see cref="Changed"/> before running it again.
    /// </summary>
    public static Outcome<T> Run<T>(
        Func<T> body, bool snapshot, Evaluator evaluator, SourcePosition at, int attempts,
        Dictionary<TimeLimit, long>? deadlines)
    {
        var wait = new SpinWait();
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var transaction = Begin(snapshot, deadlines);
            _current = transaction;
            var committed = false;
            try
            {
                var result = body();
                if (transaction._retry is null)
                {
                    committed = transaction.TryCommit(evaluator, at, ref attempt, attempts, out var changes);
                    if (committed) return new(result, transaction, changes, Retried: false);
                }
            }
            // The conflict or the retry, or whatever code that caught it threw because of it.
            catch (Exception e) when (transaction.Abandoned && MayDiscard(e))
            {
            }
            finally
            {
                _current = null;
                if (snapshot && Interlocked.Decrement(ref _snapshots) == 0) DropHistory();
                deadlines = transaction.Deadlines;
                if (!committed) transaction.UndoFrom(0);
            }

            if (transaction is { _conflicted: false, _retry: { } retriedAt })
            {
                if (transaction._reads.Count == 0 && transaction._wakeAt is null) throw evaluator.NothingToWaitFor(retriedAt);
                return new(default!, transaction, null, Retried: true);
            }

            transaction.Recycle();

            wait.SpinOnce();
        }

        throw evaluator.GivingUp(at);
    }

    internal readonly record struct Outcome<T>(
        T Result, Transaction Transaction, List<Committed>? Changes, bool Retried);

    private bool Abandoned => _conflicted || _retry is not null;

    // Whether an abandoned attempt may drop an exception: not one that is ending what runs it.
    private static bool MayDiscard(Exception e) => e is not ProcessExit and not OperationCanceledException;

    public void Retry(SourcePosition at)
    {
        _retry = at;
        Abandon();
    }

    /// <summary>
    /// Runs a branch of or-else. If it calls retry, what it wrote and what it left to be done on commit are dropped, and
    /// this is false. What it read is still waited on, as taking another branch depended on it.
    /// </summary>
    public bool TryBranch<T>(Func<T> branch, out T result)
    {
        var writes = _writes.Count == 0 ? null : new Dictionary<TRefCell, SExprBase>(_writes, ReferenceEqualityComparer.Instance);
        var commutes = CopyCommutes();
        var claims = _claims is null ? null : new Dictionary<TRefCell, KeptType>(_claims, ReferenceEqualityComparer.Instance);
        var (sends, afterCommit, undo) = (Sends.Count, AfterCommit.Count, _undo?.Count ?? 0);
        result = default!;
        try
        {
            result = branch();
            if (_retry is null) return true;
        }
        catch (Exception e) when (_retry is not null && !_conflicted && MayDiscard(e))
        {
        }

        _retry = null;
        _writes.Clear();
        foreach (var (cell, value) in writes ?? []) _writes.Add(cell, value);
        (_commutes, _claims) = (commutes, claims);
        DropActions(sends, afterCommit);
        UndoFrom(undo);
        return false;
    }

    /// <summary>
    /// Completes once something read here has been committed to since the transaction began, or a time limit that it
    /// reached runs out, or is cancelled with the token. Either way it leaves nothing on the trefs.
    /// </summary>
    public Task<bool> Changed(CancellationToken cancel)
    {
        var woken = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = _reads.ToArray();
        foreach (var cell in reads)
        {
            // A commit holds the gate while it writes and wakes, so it cannot slip between the check and the wait.
            lock (cell.Gate)
            {
                if (cell.State.Version > _began) woken.TrySetResult(true);
                else (cell.Waiting ??= []).Add(woken);
            }

            if (woken.Task.IsCompleted) break;
        }

        var timer = _wakeAt is { } wakeAt
            ? new Timer(_ => woken.TrySetResult(true), null,
                Math.Max(0, wakeAt - System.Environment.TickCount64), Timeout.Infinite)
            : null;
        var registration = cancel.Register(() => woken.TrySetCanceled(cancel));
        woken.Task.ContinueWith(_ =>
        {
            timer?.Dispose();
            registration.Dispose();
            foreach (var cell in reads)
                lock (cell.Gate)
                    cell.Waiting?.Remove(woken);
        }, TaskScheduler.Default);
        return woken.Task;
    }

    private void UndoFrom(int start)
    {
        if (_undo is null) return;
        for (var i = start; i < _undo.Count; i++) _undo[i]();
        _undo.RemoveRange(start, _undo.Count - start);
    }

    public bool IsSnapshot => _snapshot;

    public SExprBase Read(TRefCell cell)
    {
        if (Running == Phase.Commute) throw Evaluator.CommuteUsedTref();
        if (_writes.TryGetValue(cell, out var written)) return written;
        if (Running == Phase.Validator && _staged?.TryGetValue(cell, out var staged) == true) return staged;

        var state = Settled(cell);
        if (state.Version > _began)
        {
            var then = _snapshot ? state.Older : null;
            while (then is not null && then.Version > _began) then = then.Older;
            if (then is null) Conflict(cell);
            state = then!;
        }

        _reads.Add(cell);
        // Once the body has seen the value, it may depend on it, so what was left for the commit is done now.
        if (Running != Phase.Body || _commutes is null || !_commutes.TryGetValue(cell, out var pending)) return state.Value;
        // Left pending until it has worked, so that one that throws is not lost when the body catches that.
        var value = Commuted(state.Value, pending);
        _commutes.Remove(cell);
        return _writes[cell] = value;
    }

    /// <summary>The type that the tref keeps, or that this transaction has given it.</summary>
    public KeptType? KeptOf(TRefCell cell) => cell.State.Kept ?? _claims?.GetValueOrDefault(cell);

    // Gives the tref the type at the commit, if it has none and what this transaction sees in it is of the type. A
    // validator only looks, so it gives none.
    public bool Claim(TRefCell cell, KeptType kept, Func<SExprBase, bool> admits)
    {
        if (KeptOf(cell) is { } already) return already.Is(kept.Type);
        var value = Read(cell);
        if (!admits(value)) return false;
        if (Running != Phase.Body) return true;
        (_claims ??= new(ReferenceEqualityComparer.Instance)).TryAdd(cell, kept);
        // A keyword held for an enum is written as its value.
        var held = Evaluator.AsHeld(value, kept);
        if (!ReferenceEquals(held, value)) Write(cell, held);
        return KeptOf(cell)!.Is(kept.Type);
    }

    // The same outside any transaction. The new state is a commit of its own, so that a transaction that has written
    // the tref without knowing its type runs again.
    public static bool ClaimNow(TRefCell cell, KeptType kept, Func<SExprBase, bool> admits)
    {
        while (true)
        {
            var seen = Settled(cell);
            if (seen.Kept is { } already) return already.Is(kept.Type);
            if (!admits(seen.Value)) return false;
            // Outside the lock, as it may run a type's test.
            var held = Evaluator.AsHeld(seen.Value, kept);
            lock (cell.Gate)
            {
                if (cell.State != seen) continue;
                var keep = Volatile.Read(ref _snapshots) > 0;
                if (keep && seen.Older is null) _keeping.Enqueue(cell);
                cell.State = new(held, Interlocked.Increment(ref _commits))
                {
                    Older = keep ? Trimmed(seen) : null,
                    Kept = kept
                };
                return true;
            }
        }
    }

    public void Write(TRefCell cell, SExprBase value)
    {
        RefuseChangeOutsideBody();
        _commutes?.Remove(cell);
        _writes[cell] = value;
    }

    /// <summary>
    /// Leaves a change to be made to whatever the cell holds at the commit, so that other commits to it are no conflict.
    /// A cell that the body has read or written is changed at once.
    /// </summary>
    public void Commute(TRefCell cell, Func<SExprBase, SExprBase> change)
    {
        RefuseChangeOutsideBody();
        if (_writes.ContainsKey(cell) || _reads.Contains(cell))
        {
            var value = Read(cell);
            _writes[cell] = Commuted(value, [change]);
            return;
        }

        _commutes ??= new(ReferenceEqualityComparer.Instance);
        if (!_commutes.TryGetValue(cell, out var pending)) _commutes.Add(cell, pending = []);
        pending.Add(change);
    }

    private void RefuseChangeOutsideBody()
    {
        if (Running == Phase.Validator) throw Evaluator.ValidatorWrote();
        if (Running == Phase.Commute) throw Evaluator.CommuteUsedTref();
    }

    private SExprBase Commuted(SExprBase value, List<Func<SExprBase, SExprBase>> changes)
    {
        var running = Running;
        Running = Phase.Commute;
        try
        {
            foreach (var change in changes) value = change(value);
            return value;
        }
        finally
        {
            Running = running;
        }
    }

    // What is about to be committed, which is what a validator that reads any of it sees.
    private void Validate(Evaluator evaluator, SourcePosition at, Dictionary<TRefCell, SExprBase> values)
    {
        if (!AnyValidated(values)) return;
        (Running, _staged) = (Phase.Validator, values);
        try
        {
            // A copy, as a validator that reads may add to the writes.
            foreach (var (cell, value) in values.ToArray()) evaluator.ValidateCommit(cell, value, at);
        }
        finally
        {
            (Running, _staged) = (Phase.Body, null);
        }
    }

    private static bool AnyValidated(Dictionary<TRefCell, SExprBase> values)
    {
        foreach (var (cell, _) in values)
            if (cell.Watching.Validator is not null)
                return true;
        return false;
    }

    private Dictionary<TRefCell, List<Func<SExprBase, SExprBase>>>? CopyCommutes()
    {
        if (_commutes is null) return null;
        var copy = new Dictionary<TRefCell, List<Func<SExprBase, SExprBase>>>(ReferenceEqualityComparer.Instance);
        foreach (var (cell, pending) in _commutes) copy.Add(cell, [.. pending]);
        return copy;
    }

    private void DropActions(int sends, int afterCommit)
    {
        Sends.RemoveRange(sends, Sends.Count - sends);
        AfterCommit.RemoveRange(afterCommit, AfterCommit.Count - afterCommit);
    }

    /// <summary>Registers how to forget something kept from what this attempt saw, should it not commit.</summary>
    public void Forget(Action undo) => (_undo ??= []).Add(undo);

    // What the cell holds once no commit is part way through writing it, so that no reader sees half of a commit.
    public static TRefCell.Versioned Settled(TRefCell cell)
    {
        var wait = new SpinWait();
        while (true)
        {
            if (cell.Committing is null)
            {
                var state = cell.State;
                if (cell.Committing is null) return state;
            }

            wait.SpinOnce();
        }
    }

    private void Conflict(TRefCell cell)
    {
        cell.CountConflict();
        _conflicted = true;
        Abandon();
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void Abandon() => throw new TransactionConflict();

    // Each time the commutes have to be worked out again counts as one of the attempts.
    private bool TryCommit(
        Evaluator evaluator, SourcePosition at, ref int attempt, int attempts, out List<Committed>? changes)
    {
        changes = null;
        if (_conflicted) return false;
        // What it read was all as of when it began, so it can be said to have run then.
        if (_writes.Count == 0 && _commutes is not { Count: > 0 } && _claims is null) return true;
        if (_commutes is not { Count: > 0 })
        {
            Validate(evaluator, at, _writes);
            return TryPublish(_writes, null, ref changes, out _);
        }

        // The commutes are worked out with nothing locked, and again if another commit got to one of their cells first.
        var (sends, afterCommit) = (Sends.Count, AfterCommit.Count);
        var wait = new SpinWait();
        for (; attempt < attempts; attempt++)
        {
            var values = new Dictionary<TRefCell, SExprBase>(_writes, ReferenceEqualityComparer.Instance);
            var bases = new List<(TRefCell Cell, long Version)>(_commutes.Count);
            foreach (var (cell, pending) in _commutes)
            {
                var state = Settled(cell);
                bases.Add((cell, state.Version));
                values[cell] = Commuted(state.Value, pending);
            }

            Validate(evaluator, at, values);
            if (TryPublish(values, bases, ref changes, out var overtaken)) return true;
            if (!overtaken) return false;
            DropActions(sends, afterCommit);
            // Never sleeping, as only the functions are run again, and a sleeper would be overtaken all the more.
            wait.SpinOnce(sleep1Threshold: -1);
        }

        return false;
    }

    // Writes the values if all that the body depended on is unchanged. A commuted cell need only be as it was when its
    // value was worked out, and when one is not, this is overtaken.
    private bool TryPublish(
        Dictionary<TRefCell, SExprBase> values, List<(TRefCell Cell, long Version)>? commuted,
        ref List<Committed>? changes, out bool overtaken)
    {
        overtaken = false;
        var targets = _targets;
        targets.Clear();
        foreach (var (cell, _) in values) targets.Add(cell);
        if (_claims is not null)
            foreach (var (cell, _) in _claims)
                if (!values.ContainsKey(cell))
                    targets.Add(cell);
        if (targets.Count > 1) targets.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        var locked = 0;
        var keep = false;
        try
        {
            for (; locked < targets.Count; locked++)
            {
                targets[locked].Gate.Enter();
                targets[locked].Committing = this;
            }

            // A full fence, so that of two commits that each write what the other read, one sees the other.
            var version = Interlocked.Increment(ref _commits);
            // Serialisable needs what was only read to be unchanged too. Snapshot isolation checks only the writes.
            if (((_snapshot ? null : Stale(_reads)) ?? Stale(_writes.Keys) ?? StaleClaim()) is { } stale)
            {
                stale.CountConflict();
                return false;
            }

            foreach (var (cell, seen) in commuted ?? [])
            {
                if (cell.State.Version == seen) continue;
                cell.CountConflict();
                overtaken = true;
                return false;
            }

            keep = Volatile.Read(ref _snapshots) > 0;
            foreach (var cell in targets)
            {
                var old = cell.State.Value;
                // One that is only claimed keeps its value, and tells nobody.
                var changed = values.TryGetValue(cell, out var value);
                var kept = KeptOf(cell);
                if (keep && cell.State.Older is null) _keeping.Enqueue(cell);
                cell.State = new(changed ? value! : old, version) { Older = keep ? Trimmed(cell.State) : null, Kept = kept };
                if (!changed) continue;
                if (!cell.Watching.Watches.IsEmpty) (changes ??= []).Add(new(cell, old, value!));
                if (cell.Waiting is not { } waiting) continue;
                cell.Waiting = null;
                foreach (var each in waiting) each.TrySetResult(true);
            }

            return true;
        }
        finally
        {
            while (--locked >= 0)
            {
                targets[locked].Committing = null;
                targets[locked].Gate.Exit();
            }

            // The last snapshot may have ended while this was writing, after it looked for trefs to drop from.
            if (keep && Volatile.Read(ref _snapshots) == 0) DropHistory();
        }
    }

    private static void DropHistory()
    {
        while (Volatile.Read(ref _snapshots) == 0 && _keeping.TryDequeue(out var cell))
        {
            lock (cell.Gate)
            {
                // One that began since may need them, as a commit here could have come after it.
                if (Volatile.Read(ref _snapshots) == 0) cell.State.Older = null;
                else _keeping.Enqueue(cell);
            }
        }
    }

    private static TRefCell.Versioned Trimmed(TRefCell.Versioned newest)
    {
        var oldest = newest;
        for (var kept = 1; kept < History && oldest.Older is not null; kept++) oldest = oldest.Older;
        oldest.Older = null;
        return newest;
    }

    private TRefCell? StaleClaim()
    {
        if (_claims is null) return null;
        foreach (var (cell, _) in _claims)
            if (IsStale(cell))
                return cell;
        return null;
    }

    // The first of the cells that another transaction has committed to, or is committing to. Overloaded so that
    // neither collection's enumerator is boxed.
    private TRefCell? Stale(HashSet<TRefCell> cells)
    {
        foreach (var cell in cells)
            if (IsStale(cell))
                return cell;
        return null;
    }

    private TRefCell? Stale(Dictionary<TRefCell, SExprBase>.KeyCollection cells)
    {
        foreach (var cell in cells)
            if (IsStale(cell))
                return cell;
        return null;
    }

    private bool IsStale(TRefCell cell) =>
        cell.Committing is { } other && other != this || cell.State.Version > _began;
}
