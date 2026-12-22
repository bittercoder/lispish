namespace Lispish;

/// <summary>
/// The flag shared by every operation that belongs to one choice, such as the clauses of a <c>select</c>. The first operation
/// to claim it wins, and the rest are then dead: a channel skips them and never completes them. An operation that is not part of
/// a choice has a commit of its own.
/// </summary>
public sealed class ChanCommit
{
    private static long _nextId;

    private readonly long _id = Interlocked.Increment(ref _nextId);
    private volatile bool _active = true;

    /// <summary>True until the commit has been claimed.</summary>
    public bool IsActive => _active;

    /// <summary>Claims the commit. Only one caller ever gets true.</summary>
    public bool TryClaim()
    {
        if (!_active) return false;
        lock (this)
        {
            if (!_active) return false;
            _active = false;
            return true;
        }
    }

    /// <summary>
    /// Claims two commits together, or neither, so that both ends of a hand-off are decided at once. The locks are taken in
    /// the order of the commits' ids, so two channels doing this at the same time cannot wait for each other.
    /// </summary>
    internal static PairClaim TryClaimBoth(ChanCommit first, ChanCommit second)
    {
        var (low, high) = first._id < second._id ? (first, second) : (second, first);
        lock (low)
        lock (high)
        {
            if (!first._active) return PairClaim.FirstDead;
            if (!second._active) return PairClaim.SecondDead;
            first._active = false;
            second._active = false;
            return PairClaim.Both;
        }
    }
}

internal enum PairClaim { Both, FirstDead, SecondDead }

/// <summary>How a take ended, or <see cref="Empty"/> for a non-blocking take that found nothing.</summary>
public enum ChanTakeStatus
{
    /// <summary>A value was taken.</summary>
    Taken,
    /// <summary>Nothing is there now, but the channel is open (only from <see cref="Chan.TryTake"/>).</summary>
    Empty,
    /// <summary>The channel is closed and drained.</summary>
    Closed,
    /// <summary>The channel was closed with an error and is drained: <see cref="ChanTakeResult.Error"/> is that error.</summary>
    Faulted,
}

/// <summary>The outcome of a take: a status, and the value when the status is <see cref="ChanTakeStatus.Taken"/>.</summary>
public readonly record struct ChanTakeResult(ChanTakeStatus Status, object? Value = null, Exception? Error = null);

/// <summary>
/// A put that is waiting, or about to be tried, on a channel. Subclass it to take part in a choice: give it the choice's
/// <see cref="ChanCommit"/>, and the channel will complete at most one of the operations that share it.
/// </summary>
/// <param name="commit">The commit shared with the other operations of the same choice.</param>
/// <param name="value">What to put; never null.</param>
public abstract class ChanPutHandler(ChanCommit commit, object value)
{
    /// <summary>The commit this operation shares with the others of its choice.</summary>
    public ChanCommit Commit { get; } = commit;

    /// <summary>The value to put.</summary>
    public object Value { get; } = value ?? throw new ArgumentNullException(nameof(value));

    /// <summary>
    /// Called once, after the channel has let go of its lock, when the put has been decided: true if the value went in
    /// (buffered or handed to a taker), false if the channel was closed. May run before the registering call returns.
    /// </summary>
    public abstract void Complete(bool accepted);
}

/// <summary>A take that is waiting, or about to be tried, on a channel. See <see cref="ChanPutHandler"/>.</summary>
/// <param name="commit">The commit shared with the other operations of the same choice.</param>
public abstract class ChanTakeHandler(ChanCommit commit)
{
    /// <summary>The commit this operation shares with the others of its choice.</summary>
    public ChanCommit Commit { get; } = commit;

    /// <summary>
    /// Called once, after the channel has let go of its lock, when the take has been decided: with a value, or with
    /// <see cref="ChanTakeStatus.Closed"/> or <see cref="ChanTakeStatus.Faulted"/>. May run before the registering call returns.
    /// </summary>
    public abstract void Complete(ChanTakeResult result);
}

/// <summary>The error for an operation that would leave a channel with more waiting operations than it allows, which is most likely a leak.</summary>
public sealed class ChanPendingLimitException(int limit, string operation)
    : InvalidOperationException($"More than {limit} {operation} are pending on one channel; something is not taking from or putting to it, or the limit is too low.")
{
    /// <summary>The limit that was passed.</summary>
    public int Limit { get; } = limit;
}
