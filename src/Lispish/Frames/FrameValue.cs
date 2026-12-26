using System.Collections.Immutable;
using System.Text;

namespace Lispish;

/// <summary>
/// A data frame: a table of named, typed columns of one length, which never changes. As a sequence it is its rows, each
/// a map keyed by the columns' names as keywords.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record FrameValue : SExprBase, ISequence
{
    internal override string KindName => "Frame";

    internal override bool? SameRowsAs(SExprBase other) => other is FrameValue frame ? SameRows(frame) : null;

    private readonly Dictionary<string, int> _indexes = new(StringComparer.Ordinal);
    private KeywordValue[]? _keys; // the columns' names as the keys of a row, made when a row first is

    /// <summary>A frame of columns whose names differ and whose lengths are <paramref name="height"/>.</summary>
    public FrameValue(ImmutableArray<FrameColumn> columns, int height)
    {
        Columns = columns;
        Height = height;
        for (var i = 0; i < columns.Length; i++) _indexes.Add(columns[i].Name, i);
    }

    public ImmutableArray<FrameColumn> Columns { get; }

    /// <summary>The number of rows, which a frame has even where it has no columns.</summary>
    public int Height { get; }

    public int Width => Columns.Length;

    public bool IsImmutable => Columns.All(c => c.IsImmutable);

    /// <summary>Where the column of a name is, or -1.</summary>
    public int IndexOf(string name) => _indexes.GetValueOrDefault(name, -1);

    public FrameColumn? Column(string name) => IndexOf(name) is var index and >= 0 ? Columns[index] : null;

    /// <summary>The rows at these places, in that order. A row below 0 gives a row of missing cells.</summary>
    public FrameValue Take(ReadOnlySpan<int> rows)
    {
        var columns = ImmutableArray.CreateBuilder<FrameColumn>(Width);
        foreach (var column in Columns) columns.Add(column.Take(rows));
        return new FrameValue(columns.MoveToImmutable(), rows.Length);
    }

    /// <summary>The first rows, or all of them where there are no more than that.</summary>
    public FrameValue Head(int rows) => rows >= Height ? this : Slice(0, rows);

    /// <summary>The rows from a place on, as many as the count, which share their cells with this frame.</summary>
    public FrameValue Slice(int start, int rows) => new([.. Columns.Select(c => c.Slice(start, rows))], rows);

    /// <summary>This frame with each cell that could be changed replaced by what <paramref name="copy"/> gives.</summary>
    public FrameValue Copied(Func<SExprBase, SExprBase> copy)
    {
        if (IsImmutable) return this;
        return new FrameValue(
            [.. Columns.Select(c => c.IsImmutable
                ? c
                : FrameColumn.Any(c.Name, [.. Enumerable.Range(0, Height).Select(i => copy(c[i]))]))], Height);
    }

    public MapValue Row(int row)
    {
        var map = MapValue.Empty.Items.ToBuilder();
        var keys = _keys ??= [.. Columns.Select(c => new KeywordValue(c.Name))];
        for (var i = 0; i < keys.Length; i++) map[keys[i]] = Columns[i][row];
        return new MapValue(map.ToImmutable());
    }

    public bool TryUncons(out SExprBase first, out ISequence rest) => FrameRows.TryUncons(this, 0, out first, out rest);

    /// <summary>
    /// Whether two frames have the same rows, told a column at a time without making the rows. The order of the columns
    /// makes no difference to a row, and frames with no rows are all equal, as empty sequences are.
    /// </summary>
    public bool SameRows(FrameValue other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (Height != other.Height) return false;
        if (Height == 0) return true;
        if (Width != other.Width) return false;
        foreach (var column in Columns)
            if (other.Column(column.Name) is not { } match || !column.SameCells(match))
                return false;
        return true;
    }

    // As a sequence, a frame equals any sequence of the same row maps.
    public bool Equals(FrameValue? other) => other is not null && Sequences.AreEqual(this, other);
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax()
    {
        var text = new StringBuilder("#<frame ").Append(Suggest.Plural(Height, "row"));
        foreach (var column in Columns) text.Append(" :").Append(column.Name);
        return text.Append('>').ToString();
    }
}

/// <summary>What is left of a frame's rows after some of the first ones, as a sequence of row maps.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record FrameRows(FrameValue Frame, int Start) : SExprBase, ISequence
{
    internal override string KindName => KindNames.List;

    public static bool TryUncons(FrameValue frame, int row, out SExprBase first, out ISequence rest)
    {
        if (row >= frame.Height)
        {
            (first, rest) = (null!, List.Empty);
            return false;
        }

        (first, rest) = (frame.Row(row), new FrameRows(frame, row + 1));
        return true;
    }

    public bool TryUncons(out SExprBase first, out ISequence rest) => TryUncons(Frame, Start, out first, out rest);

    public bool Equals(FrameRows? other) => other is not null && Sequences.AreEqual(this, other);
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax() => Sequences.ToSyntax(this);
}

/// <summary>
/// A frame with its rows in groups, which f/group-by gives and f/agg summarises. It never changes.
/// <see cref="KeyColumns"/> hold the value of each key for each group, and <see cref="Ids"/> the group of each row.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
internal sealed record GroupedFrameValue(FrameValue Frame, ImmutableArray<FrameColumn> KeyColumns, int[] Ids, int Count)
    : SExprBase
{
    internal override string KindName => "GroupedFrame";

    public string KeyNames => string.Join(" ", KeyColumns.Select(c => ":" + c.Name));

    public string Summary => $"grouped by {KeyNames}, {Suggest.Plural(Count, "group")}";

    public bool Equals(GroupedFrameValue? other) => other is not null && Frame.Equals(other.Frame)
        && KeyColumns.Length == other.KeyColumns.Length && KeyNames == other.KeyNames && Ids.SequenceEqual(other.Ids);

    public override int GetHashCode() => HashCode.Combine(KeyNames, Count, Ids.Length);

    public override string ToSyntax() =>
        $"#<grouped frame by {KeyNames}, {Suggest.Plural(Count, "group")}, {Suggest.Plural(Frame.Height, "row")}>";
}
