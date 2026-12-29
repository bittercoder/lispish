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

    // Counts commits. A value is visible to a transaction that began after the commit that wrote it.
    private static long _commits;

    private readonly long _began = Interlocked.Read(ref _commits);
    private readonly HashSet<TRefCell> _reads = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TRefCell, SExprBase> _writes = new(ReferenceEqualityComparer.Instance);
    private bool _conflicted;
    private SourcePosition? _retry;
    private List<Action>? _undo;

    public static Transaction? Current => _current;

    /// <summary>What to do once it has committed, in order. A transaction that runs again starts with none.</summary>
    public List<Action> Sends { get; } = [];

    public List<Action> AfterCommit { get; } = [];

    public IReadOnlyDictionary<TRefCell, SExprBase> Writes => _writes;

    /// <summary>
    /// Runs the body in new transactions until one commits or calls retry. The caller checks that there is none already.
    /// <paramref name="beforeCommit"/> runs inside it, and refuses the commit by throwing. A retry gives no result, and
    /// <c>Retried</c>: wait on the transaction's <see cref="Changed"/> before running it again.
    /// </summary>
    public static Outcome<T> Run<T>(
        Func<T> body, Action<Transaction> beforeCommit, int attempts, Func<Exception> givingUp,
        Func<SourcePosition, Exception> nothingToWaitFor)
    {
        var wait = new SpinWait();
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var transaction = new Transaction();
            _current = transaction;
            var committed = false;
            try
            {
                var result = body();
                if (transaction._retry is null)
                {
                    beforeCommit(transaction);
                    committed = transaction.TryCommit(out var changes);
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
                if (!committed) transaction.UndoFrom(0);
            }

            if (transaction is { _conflicted: false, _retry: { } at })
            {
                if (transaction._reads.Count == 0) throw nothingToWaitFor(at);
                return new(default!, transaction, [], Retried: true);
            }

            wait.SpinOnce();
        }

        throw givingUp();
    }

    internal readonly record struct Outcome<T>(
        T Result, Transaction Transaction, List<Committed> Changes, bool Retried);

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
        Sends.RemoveRange(sends, Sends.Count - sends);
        AfterCommit.RemoveRange(afterCommit, AfterCommit.Count - afterCommit);
        UndoFrom(undo);
        return false;
    }

    /// <summary>
    /// Completes once something read here has been committed to since the transaction began, or is cancelled with the
    /// token. Either way it leaves nothing on the trefs.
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

        var registration = cancel.Register(() => woken.TrySetCanceled(cancel));
        woken.Task.ContinueWith(_ =>
        {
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

    public SExprBase Read(TRefCell cell)
    {
        if (_writes.TryGetValue(cell, out var written)) return written;

        var state = Settled(cell);
        if (state.Version > _began) Conflict();
        _reads.Add(cell);
        return state.Value;
    }

    public void Write(TRefCell cell, SExprBase value)
    {
        if (Validating)
            throw Evaluator.ValidatorWrote();
        _writes[cell] = value;
    }

    /// <summary>Set while validators run, as a value they wrote would not be validated.</summary>
    public bool Validating { get; set; }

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

    private void Conflict()
    {
        _conflicted = true;
        Abandon();
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void Abandon() => throw new TransactionConflict();

    private bool TryCommit(out List<Committed> changes)
    {
        changes = [];
        if (_conflicted) return false;
        // What it read was all as of when it began, so it can be said to have run then.
        if (_writes.Count == 0) return true;

        var targets = _writes.Keys.ToArray();
        Array.Sort(targets, static (a, b) => a.Id.CompareTo(b.Id));
        var locked = 0;
        try
        {
            for (; locked < targets.Length; locked++)
            {
                targets[locked].Gate.Enter();
                targets[locked].Committing = this;
            }

            // A full fence, so that of two commits that each write what the other read, one sees the other.
            var version = Interlocked.Increment(ref _commits);
            // Serialisable, so what was only read must be unchanged too. Snapshot isolation would check only the writes.
            if (!Unchanged(_reads) || !Unchanged(targets)) return false;

            foreach (var cell in targets)
            {
                var (old, value) = (cell.State.Value, _writes[cell]);
                cell.State = new(value, version);
                changes.Add(new(cell, old, value));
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
        }
    }

    private bool Unchanged(IEnumerable<TRefCell> cells)
    {
        foreach (var cell in cells)
            if (cell.Committing is { } other && other != this || cell.State.Version > _began)
                return false;
        return true;
    }
}
