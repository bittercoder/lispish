using System.Collections.Immutable;

namespace Lispish;

/// <summary>
/// A fixed run of values read by index: <c>#(1 2 3)</c> or <c>(vector 1 2 3)</c>. It never changes, and is a
/// sequence, so <c>map</c>, <c>count</c>, <c>first</c>, <c>nth</c> and <c>concat</c> take it. Its items are
/// <see cref="SExprBase"/> values, as a record's are.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record VectorValue(ImmutableArray<SExprBase> Items) : SExprBase, ISequence, IReadOnlyList<SExprBase>
{
    public int Count => Items.Length;

    public SExprBase this[int index] => Items[index];

    public IEnumerator<SExprBase> GetEnumerator() => ((IEnumerable<SExprBase>)Items).GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    public static VectorValue Of(IEnumerable<SExprBase> items) => new([.. items]);

    public bool TryUncons(out SExprBase first, out ISequence rest)
    {
        if (Items.IsEmpty)
        {
            (first, rest) = (null!, List.Empty);
            return false;
        }

        (first, rest) = (Items[0], new VectorTail(Items, 1));
        return true;
    }

    public bool Equals(VectorValue? other) => other is not null && Sequences.AreEqual(this, other);
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax() => "#" + Sequences.ToSyntax(this);
    public override string ToString() => ToSyntax();
}

/// <summary>What is left of a vector after some of its first items: a sequence that shares the vector's storage.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record VectorTail(ImmutableArray<SExprBase> Items, int Start) : SExprBase, ISequence
{
    public bool TryUncons(out SExprBase first, out ISequence rest)
    {
        if (Start >= Items.Length)
        {
            (first, rest) = (null!, List.Empty);
            return false;
        }

        (first, rest) = (Items[Start], new VectorTail(Items, Start + 1));
        return true;
    }

    public bool Equals(VectorTail? other) => other is not null && Sequences.AreEqual(this, other);
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax() => Sequences.ToSyntax(this);
    public override string ToString() => ToSyntax();
}

public sealed partial class Evaluator
{
    private void DefineVectors()
    {
        DefineBuiltin("vector", args => VectorValue.Of(args),
            signature: "& items", doc: "Makes a vector of the items, which is read by index and never changes. It is the same as #(1 2 3).");
        DefineBuiltin("vector?", args => args.Count == 1
            ? Boolean(args[0] is VectorValue)
            : throw new EvalException("vector? takes exactly one argument", default),
            signature: "x", doc: "True if x is a vector.");
    }
}
