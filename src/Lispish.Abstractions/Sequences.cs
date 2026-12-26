using System.Text;

namespace Lispish;

/// <summary>
/// Anything that can be read from the front: a <see cref="List"/>, a sequence produced on demand, or a record whose
/// type has the methods.
/// </summary>
public interface ISequence
{
    /// <summary>Splits off the first item. False if the sequence is empty. May run code to find out.</summary>
    bool TryUncons(out SExprBase first, out ISequence rest);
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
        if (a is IComparesRows rows && b is IComparesRows others) return rows.SameRows(others);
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
        value is ISequence && value.MayBeSequence;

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

// Two sequences that can tell whether they are equal without either being read, as two frames can.
internal interface IComparesRows
{
    bool SameRows(IComparesRows other);
}
