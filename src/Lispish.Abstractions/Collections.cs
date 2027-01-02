using System.Collections;
using System.Collections.Immutable;

namespace Lispish;

/// <summary>
/// A fixed run of values read by index: <c>[1 2 3]</c> or <c>(vector 1 2 3)</c>. It never changes, and is a
/// sequence, so <c>map</c>, <c>count</c>, <c>first</c>, <c>nth</c> and <c>concat</c> take it. Its items are
/// <see cref="SExprBase"/> values, as a record's are.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record VectorValue(ImmutableArray<SExprBase> Items) : SExprBase, ISequence, IReadOnlyList<SExprBase>
{
    internal override string KindName => KindNames.Vector;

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

    public override string ToSyntax() => Sequences.ToSyntax(this, '[', ']');
}

/// <summary>What is left of a vector after some of its first items: a sequence that shares the vector's storage.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record VectorTail(ImmutableArray<SExprBase> Items, int Start)
    : SExprBase, ISequence, IReadOnlyCollection<SExprBase>
{
    internal override string KindName => "Seq";

    public int Count => Math.Max(0, Items.Length - Start);

    public IEnumerator<SExprBase> GetEnumerator() => Items.Skip(Start).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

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
}

/// <summary>
/// A map of keys to values that never changes: <c>{:a 1 :b 2}</c> or <c>(hash-map :a 1 :b 2)</c>. <c>assoc</c> and <c>dissoc</c>
/// give another map and leave this one as it is. As a sequence it is its entries, each a two item vector, in no set order.
/// </summary>
// Items is the immutable type, here and on SetValue, so that an extension can make a changed copy without copying
// every entry. Both types are part of .NET itself.
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record MapValue(ImmutableDictionary<SExprBase, SExprBase> Items) : SExprBase
{
    internal override string KindName => KindNames.Map;

    public static readonly MapValue Empty = new(ImmutableDictionary<SExprBase, SExprBase>.Empty);

    public int Count => Items.Count;

    public ISequence Entries() => MapsAndSets.Sequence(Items.Select(Entry));

    // What an entry is as an item of the sequence.
    internal static SExprBase Entry(KeyValuePair<SExprBase, SExprBase> entry) => VectorValue.Of([entry.Key, entry.Value]);

    public bool Equals(MapValue? other) =>
        other is not null && Count == other.Count
        && Items.All(e => other.Items.TryGetValue(e.Key, out var value) && Sequences.AreEqual(e.Value, value));

    public override int GetHashCode() => Count;

    public override string ToSyntax() =>
        "{" + string.Join(" ", Items.Select(e => e.Key.ToSyntax() + " " + e.Value.ToSyntax())) + "}";
}

/// <summary>A set of values that never changes, each held once: <c>#{1 2 3}</c> or <c>(set 1 2 3)</c>.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record SetValue(ImmutableHashSet<SExprBase> Items) : SExprBase
{
    internal override string KindName => KindNames.Set;

    public static readonly SetValue Empty = new(ImmutableHashSet<SExprBase>.Empty);

    public int Count => Items.Count;

    public ISequence Members() => MapsAndSets.Sequence(Items);

    public bool Equals(SetValue? other) => other is not null && Count == other.Count && Items.SetEquals(other.Items);

    public override int GetHashCode() => Count;

    public override string ToSyntax() => "#{" + string.Join(" ", Items.Select(i => i.ToSyntax())) + "}";
}

internal static class MapsAndSets
{
    /// <summary>The items as a sequence that reads them once, however they were produced.</summary>
    public static ISequence Sequence(IEnumerable<SExprBase> items)
    {
        var all = items.ToImmutableArray();
        return all.IsEmpty ? List.Empty : new VectorTail(all, 0);
    }
}
