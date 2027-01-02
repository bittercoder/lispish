namespace Lispish;

/// <summary>
/// A value that only a transaction can change, so that several can be changed together or not at all. It can be read
/// from any thread. The value it holds should be immutable, as a transaction that is run again cannot undo a change
/// made inside one.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record TRefCell : AtomBase
{
    internal override string KindName => "TRef";

    private static long _made;

    internal TRefCell(SExprBase value) => State = new(value, 0);

    // The value and the commit that wrote it, replaced together.
    internal sealed class Versioned(SExprBase value, long version)
    {
        public SExprBase Value { get; } = value;
        public long Version { get; } = version;

        /// <summary>The type that the tref keeps, which every later state has too.</summary>
        public KeptType? Kept { get; init; }

        /// <summary>What it replaced, if a snapshot transaction may still have to read that.</summary>
        public Versioned? Older { get; set; }
    }

    private volatile Versioned _state = null!;

    internal Versioned State
    {
        get => _state;
        set => _state = value;
    }

    /// <summary>The transaction that is writing to it now, which readers wait for.</summary>
    internal volatile Transaction? Committing;

    /// <summary>Held while it is committed to. Commits take these in order of <see cref="Id"/>, so cannot deadlock.</summary>
    internal Lock Gate { get; } = new();

    /// <summary>The retries that a commit here wakes. Guarded by <see cref="Gate"/>.</summary>
    internal HashSet<TaskCompletionSource<bool>>? Waiting;

    internal long Id { get; } = Interlocked.Increment(ref _made);

    internal Watching Watching { get; } = new();

    private long _conflicts;

    /// <summary>How many times a transaction has had to run again, or work a commute out again, because this had changed.</summary>
    public long Conflicts => Interlocked.Read(ref _conflicts);

    internal void CountConflict() => Interlocked.Increment(ref _conflicts);

    /// <summary>The value last committed. Inside a transaction, <c>deref</c> gives what that transaction sees instead.</summary>
    public SExprBase Value => Transaction.Settled(this).Value;

    public bool Equals(TRefCell? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    public override string ToSyntax() => CellSyntax.Write(this, "tref", Value);
}
