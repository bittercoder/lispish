namespace Lispish;

// Thrown to run a transaction again, after another has changed what it read. It is a ControlTransfer so that a
// (catch System.Exception e ...) in the body does not take it.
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
    private List<Action>? _undo;

    public static Transaction? Current => _current;

    /// <summary>What to do once it has committed, in order. A transaction that runs again starts with none.</summary>
    public List<Action> Sends { get; } = [];

    public List<Action> AfterCommit { get; } = [];

    public IReadOnlyDictionary<TRefCell, SExprBase> Writes => _writes;

    /// <summary>
    /// Runs the body in a new transaction until it commits. The caller checks that there is none already.
    /// <paramref name="beforeCommit"/> runs inside it, and refuses the commit by throwing.
    /// </summary>
    public static (T Result, Transaction Transaction, List<Committed> Changes) Run<T>(
        Func<T> body, Action<Transaction> beforeCommit, int attempts, Func<Exception> givingUp)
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
                beforeCommit(transaction);
                committed = transaction.TryCommit(out var changes);
                if (committed) return (result, transaction, changes);
            }
            // The conflict, or whatever code that caught it threw because of it.
            catch (Exception e) when (transaction._conflicted && e is not ProcessExit and not OperationCanceledException)
            {
            }
            finally
            {
                _current = null;
                if (!committed && transaction._undo is { } undo)
                    foreach (var each in undo) each();
            }

            wait.SpinOnce();
        }

        throw givingUp();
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
        throw new TransactionConflict();
    }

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
