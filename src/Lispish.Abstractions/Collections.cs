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

/// <summary>
/// What is left of a vector after some of its first items: a sequence that shares the vector's storage. A map or set
/// read as a sequence is one too, which takes each item from it the first time that it is needed.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record VectorTail : SExprBase, ISequence, IReadOnlyCollection<SExprBase>
{
    private readonly ImmutableArray<SExprBase> _items;
    private readonly ReadOnDemand? _unread;

    public VectorTail(ImmutableArray<SExprBase> items, int start) => (_items, Start) = (items, start);

    public VectorTail(ReadOnDemand unread, int start) => (_unread, Start) = (unread, start);

    internal override string KindName => "Seq";

    public int Start { get; }

    /// <summary>All the items, including those before <see cref="Start"/>. This reads a map or set to its end.</summary>
    public ImmutableArray<SExprBase> Items => _unread?.All() ?? _items;

    private int Length => _unread?.Length ?? _items.Length;

    public int Count => Math.Max(0, Length - Start);

    public IEnumerator<SExprBase> GetEnumerator() => Items.Skip(Start).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool TryUncons(out SExprBase first, out ISequence rest)
    {
        if (Start >= Length)
        {
            (first, rest) = (null!, List.Empty);
            return false;
        }

        first = _unread is null ? _items[Start] : _unread.At(Start);
        rest = _unread is null ? new VectorTail(_items, Start + 1) : new VectorTail(_unread, Start + 1);
        return true;
    }

    public bool Equals(VectorTail? other) => other is not null && Sequences.AreEqual(this, other);
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax() => Sequences.ToSyntax(this);
}

// The items of a map or set, each taken from it once, so that every reader is given the same objects. It never changes,
// so they are the same however late they are read. Any thread may read.
internal sealed class ReadOnDemand(IEnumerable<SExprBase> source, int length)
{
    private readonly Lock _gate = new();
    private IEnumerator<SExprBase>? _source = source.GetEnumerator();
    private System.Collections.Generic.List<SExprBase>? _read = [];
    private ImmutableArray<SExprBase> _all;

    public int Length => length;

    public SExprBase At(int index)
    {
        lock (_gate)
        {
            if (_read is null) return _all[index];
            ReadTo(index + 1);
            return _read[index];
        }
    }

    public ImmutableArray<SExprBase> All()
    {
        lock (_gate)
        {
            if (_read is null) return _all;
            ReadTo(length);
            _all = [.. _read];
            _source!.Dispose();
            (_source, _read) = (null, null);
            return _all;
        }
    }

    private void ReadTo(int count)
    {
        while (_read!.Count < count && _source!.MoveNext()) _read.Add(_source.Current);
    }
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

    public ISequence Entries() => MapsAndSets.Sequence(Items.Select(Entry), Count);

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

    public ISequence Members() => MapsAndSets.Sequence(Items, Count);

    public bool Equals(SetValue? other) => other is not null && Count == other.Count && Items.SetEquals(other.Items);

    public override int GetHashCode() => Count;

    public override string ToSyntax() => "#{" + string.Join(" ", Items.Select(i => i.ToSyntax())) + "}";
}

internal static class MapsAndSets
{
    /// <summary>The items of a map or set as a sequence that reads each of them once, and only when it is needed.</summary>
    public static ISequence Sequence(IEnumerable<SExprBase> items, int count) =>
        count == 0 ? List.Empty : new VectorTail(new ReadOnDemand(items, count), 0);
}
