using System.Text;

namespace Lispish;

/// <summary>Anything that can be read from the front: a <see cref="List"/>, or a sequence produced on demand.</summary>
public interface ISequence
{
    /// <summary>Splits off the first item. False if the sequence is empty. May run code to find out.</summary>
    bool TryUncons(out SExprBase first, out ISequence rest);
}

/// <summary>An item in front of a sequence that is not a <see cref="List"/>, as made by <c>cons</c>.</summary>
public sealed record ConsSequence(SExprBase Head, ISequence Tail) : SExprBase, ISequence
{
    public bool TryUncons(out SExprBase first, out ISequence rest)
    {
        (first, rest) = (Head, Tail);
        return true;
    }

    public override string ToSyntax() => Sequences.ToSyntax(this);
    public override string ToString() => ToSyntax();
}

/// <summary>
/// A sequence whose contents are produced the first time they are needed, and then remembered. What it produces may
/// refer to further lazy sequences, so it can be endless.
/// </summary>
public sealed record LazySeq : SExprBase, ISequence
{
    private Func<ISequence>? _produce; // null once it has run
    private ISequence? _value;         // what it produced, which may itself still be lazy
    private bool _realizing;

    public LazySeq(Func<ISequence> produce, SourcePosition position = default)
    {
        _produce = produce;
        Position = position;
    }

    public bool TryUncons(out SExprBase first, out ISequence rest) => Realize().TryUncons(out first, out rest);

    // A producer may return another lazy sequence, and that one another, for as long as it takes to reach an item
    // (when filtering, say). They are followed in a loop, so the stack doesn't grow, and the links passed over are
    // dropped so they can be collected.
    private ISequence Realize()
    {
        if (_value is not null and not LazySeq) return _value;
        if (_realizing) throw new EvalException("lazy-seq depends on itself", Position);

        _realizing = true;
        try
        {
            ISequence current = this;
            while (current is LazySeq lazy)
            {
                if (lazy._value is null)
                {
                    var produced = lazy._produce!(); // if this throws, it can be tried again
                    if (ReferenceEquals(produced, this) || ReferenceEquals(produced, lazy))
                        throw new EvalException("lazy-seq depends on itself", lazy.Position);
                    (lazy._value, lazy._produce) = (produced, null);
                }

                current = lazy._value;
                _value = current;
            }

            return current;
        }
        finally
        {
            _realizing = false;
        }
    }

    // Identity: comparing contents would force them.
    public bool Equals(LazySeq? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    public override string ToSyntax() => Sequences.ToSyntax(this);
    public override string ToString() => ToSyntax();
}

internal static class Sequences
{
    // A sequence that isn't a List may be endless, along its length or in what it contains, so printing is limited.
    private const int MaxPrintedItems = 100;
    private const int MaxPrintedNesting = 10;

    [ThreadStatic] private static int t_nesting;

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
