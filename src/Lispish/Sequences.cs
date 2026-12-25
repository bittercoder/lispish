using System.Text;

namespace Lispish;

/// <summary>
/// Anything that can be read from the front: a <see cref="List"/>, a sequence produced on demand, or a record whose
/// type has the methods (see <see cref="RecordValue.IsSequence"/>).
/// </summary>
public interface ISequence
{
    /// <summary>Splits off the first item. False if the sequence is empty. May run code to find out.</summary>
    bool TryUncons(out SExprBase first, out ISequence rest);
}

/// <summary>An item in front of a sequence that is not a <see cref="List"/>, as made by <c>cons</c>.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record ConsSequence(SExprBase Head, ISequence Tail) : SExprBase, ISequence
{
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

        lock (this)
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

    // What this one link produces, for the sequence being realized.
    private ISequence Step(LazySeq realizing)
    {
        lock (this)
        {
            if (_value is null)
            {
                var produced = _produce!(); // if this throws, it can be tried again
                if (ReferenceEquals(produced, realizing) || ReferenceEquals(produced, this))
                    throw new EvalException("lazy-seq depends on itself", Position);
                (_value, _produce) = (produced, null);
            }

            return _value;
        }
    }

    // Comparing forces as many items as it takes to find a difference, which is forever for equal endless sequences.
    public bool Equals(LazySeq? other) => other is not null && Sequences.AreEqual(this, other);
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax() => Sequences.ToSyntax(this);
}

internal static class Sequences
{
    /// <summary>The items of a sequence; nothing for what is not one.</summary>
    public static IEnumerable<SExprBase> Items(SExprBase value)
    {
        for (var rest = value as ISequence; rest is not null && rest.TryUncons(out var first, out var next); rest = next)
            yield return first;
    }

    // A sequence that isn't a List may be endless, along its length or in what it contains, so printing is limited.
    private const int MaxPrintedItems = 100;
    private const int MaxPrintedNesting = 10;

    [ThreadStatic] private static int t_nesting;
    [ThreadStatic] private static int t_comparing;
    private const int MaxComparedNesting = 1000;

    // Hashing a sequence's items would force it, so all sequences nested in a list share one hash code.
    public const int HashCodeOfAny = 1;

    /// <summary>
    /// Value equality in which sequences are equal when their items are, whatever kind of sequence each one is.
    /// </summary>
    public static bool AreEqual(SExprBase a, SExprBase b)
    {
        if (!IsSequence(a) || !IsSequence(b)) return a.Equals(b);
        if (a is FrameValue frame && b is FrameValue another) return frame.SameRows(another);
        var (x, y) = ((ISequence)a, (ISequence)b);

        // Only sequences produced on demand can nest without end.
        var nests = a is not List || b is not List;
        while (!ReferenceEquals(x, y))
        {
            var more = x.TryUncons(out var first, out x);
            if (more != y.TryUncons(out var other, out y)) return false;
            if (!more) break;
            if (!(nests ? AreNestedEqual(first, other) : AreEqual(first, other))) return false;
        }

        return true;
    }

    // Counts only the comparison of items. Reading a sequence may run methods that compare, and if that recurses
    // without end it is the call depth that should be reported.
    private static bool AreNestedEqual(SExprBase a, SExprBase b)
    {
        if (t_comparing >= MaxComparedNesting)
            throw new EvalException("Sequences are nested too deeply to compare", default);

        t_comparing++;
        try
        {
            return AreEqual(a, b);
        }
        finally
        {
            t_comparing--;
        }
    }

    /// <summary>
    /// Whether a value is a sequence. Prefer this to testing for <see cref="ISequence"/>, which every record
    /// implements whether or not it is one.
    /// </summary>
    public static bool IsSequence(SExprBase value) =>
        value is ISequence && value is not RecordValue { IsSequence: false };

    public static string ToSyntax(ISequence sequence)
    {
        if (t_nesting >= MaxPrintedNesting) return "...";

        t_nesting++;
        try
        {
            var text = new StringBuilder("(");
            for (var count = 0; sequence.TryUncons(out var item, out sequence); count++)
            {
                if (count > 0) text.Append(' ');
                if (count == MaxPrintedItems)
                {
                    text.Append("...");
                    break;
                }

                text.Append(item.ToSyntax());
            }

            return text.Append(')').ToString();
        }
        finally
        {
            t_nesting--;
        }
    }
}
