using System.Text;

namespace Lispish;

/// <summary>An item in front of a sequence that is not a <see cref="List"/>, as made by <c>cons</c>.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record ConsSequence(SExprBase Head, ISequence Tail) : SExprBase, ISequence
{
    // The type that this item and all after it were found to fit.
    internal object? Checked;

    internal override string KindName => KindNames.List;

    public bool TryUncons(out SExprBase first, out ISequence rest)
    {
        (first, rest) = (Head, Tail);
        return true;
    }

    public bool Equals(ConsSequence? other) => other is not null && Sequences.AreEqual(this, other);
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax() => Sequences.ToSyntax(this);
}

/// <summary>
/// A sequence whose contents are produced the first time they are needed, and then remembered. What it produces may
/// refer to further lazy sequences, so it can be endless.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record LazySeq : SExprBase, ISequence
{
    // The type that each item is checked against as it is made.
    internal object? Checked;

    internal override string KindName => KindNames.List;

    private Func<ISequence>? _produce; // null once it has run
    private volatile ISequence? _value; // what it produced, which may itself still be lazy
    private bool _realizing;

    public LazySeq(Func<ISequence> produce, SourcePosition position = default)
    {
        _produce = produce;
        Position = position;
    }

    public bool TryUncons(out SExprBase first, out ISequence rest) => Realize().TryUncons(out first, out rest);

    /// <summary>What it has produced so far, without producing anything: null if it is yet to run.</summary>
    internal ISequence? Produced => _value;

    // A producer may return another lazy sequence, and that one another, for as long as it takes to reach an item
    // (when filtering, say). They are followed in a loop, so the stack doesn't grow, and the links passed over are
    // dropped so they can be collected.
    // Only one thread produces a sequence, while any others that want it wait. A thread locks each link it follows
    // after the one it started from, which is the same order for all of them, so they can't deadlock on each other.
    private ISequence Realize()
    {
        if (_value is { } known and not LazySeq) return known;

        using (Locked())
        {
            if (_value is { } produced and not LazySeq) return produced;
            if (_realizing) throw new EvalException("lazy-seq depends on itself", Position);

            _realizing = true;
            try
            {
                ISequence current = this;
                while (current is LazySeq lazy)
                {
                    current = lazy.Step(this);
                    _value = current;
                }

                return current;
            }
            finally
            {
                _realizing = false;
            }
        }
    }

    private Held Locked()
    {
        if (!Debugger.MustNotWait) Monitor.Enter(this);
        else if (!Monitor.TryEnter(this, TimeSpan.FromSeconds(2)))
            throw new EvalException(
                "This lazy sequence is being produced by code that hasn't finished, so it can't be read. "
                + "Continue the program, or type its name alone to see what it has so far.", Position);
        return new Held(this);
    }

    private readonly ref struct Held(object held)
    {
        public void Dispose() => Monitor.Exit(held);
    }

    // What this one link produces, for the sequence being realized.
    private ISequence Step(LazySeq realizing)
    {
        using (Locked())
        {
            if (_value is null)
            {
                var produce = _produce!;
                var produced = produce(); // if this throws, it can be tried again
                if (ReferenceEquals(produced, realizing) || ReferenceEquals(produced, this))
                    throw new EvalException("lazy-seq depends on itself", Position);
                (_value, _produce) = (produced, null);
                // What it saw in a transaction may never be committed.
                Transaction.Current?.Forget(() => (_value, _produce) = (null, produce));
            }

            return _value;
        }
    }

    // Comparing forces as many items as it takes to find a difference, which is forever for equal endless sequences.
    public bool Equals(LazySeq? other) => other is not null && Sequences.AreEqual(this, other);
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax() => Sequences.ToSyntax(this);
}

internal static class ProducedItems
{
    // Null stands for a rest that has not been produced, which is not produced here, as that could go on for ever.
    public static IEnumerable<SExprBase?> Of(ISequence sequence)
    {
        while (true)
        {
            if (sequence is LazySeq lazy)
            {
                if (lazy.Produced is not { } produced)
                {
                    yield return null;
                    yield break;
                }

                sequence = produced;
                continue;
            }

            // Both of these hand over their items without running anything.
            if (!sequence.TryUncons(out var item, out sequence)) yield break;
            yield return item;
        }
    }

    public static bool IsPlain(SExprBase value) => value is List or ConsSequence or LazySeq or VectorTail;
}
