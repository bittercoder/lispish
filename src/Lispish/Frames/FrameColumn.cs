namespace Lispish;

/// <summary>What the cells of a column are. A cell of any type can also be missing, which reads as nil.</summary>
internal enum FrameType
{
    Int,
    Double,
    Decimal,
    String,
    Bool,
    Date,
    Any
}

internal static class FrameTypes
{
    public static bool IsNumeric(this FrameType type) => type is FrameType.Int or FrameType.Double or FrameType.Decimal;

    /// <summary>The type that a program names in :types, which cannot name any.</summary>
    public static bool TryParse(string name, out FrameType type) =>
        Enum.TryParse(name, ignoreCase: true, out type) && type != FrameType.Any && name == type.Name();

    /// <summary>The type as a program and a message write it, such as int.</summary>
    public static string Name(this FrameType type) => type.ToString().ToLowerInvariant();

    /// <summary>
    /// The one type that values of both fit, where the first is null before there are any. An int fits a double or a
    /// decimal column; nothing else mixes, and any other pair is of any.
    /// </summary>
    public static FrameType Unify(FrameType? found, FrameType next)
    {
        if (found is null || found == next) return next;
        if (found == FrameType.Int && next is FrameType.Double or FrameType.Decimal) return next;
        return next == FrameType.Int && found is FrameType.Double or FrameType.Decimal ? found.Value : FrameType.Any;
    }
}

/// <summary>
/// A named column of a frame, which never changes. Its cells are held in an array of their own type, with a mask of the
/// missing ones, so that a slice or a column picked into another frame shares them.
/// </summary>
internal abstract class FrameColumn(string name, FrameType type)
{
    public string Name { get; } = name;
    public FrameType Type { get; } = type;

    public abstract int Length { get; }

    /// <summary>The value of a cell, which is nil where it is missing.</summary>
    public abstract SExprBase this[int row] { get; }

    /// <summary>Some of the cells, which shares them with this column.</summary>
    public abstract FrameColumn Slice(int start, int count);

    /// <summary>Which cells of a typed column are missing, or empty where it has no such mark.</summary>
    public virtual ReadOnlySpan<bool> Marks => default;

    /// <summary>How many cells are not missing.</summary>
    public virtual int Present() => Length - Marks.Count(true);

    /// <summary>A column of the one cell that this has, in as many rows.</summary>
    public abstract FrameColumn Repeat(int count);

    /// <summary>
    /// The cells of this and of another column, put at the places given for each, or null where the two are not of one
    /// kind, or nothing is held, and the type of the whole has to be told from its values.
    /// </summary>
    public virtual FrameColumn? Merge(FrameColumn other, int[] places, int[] otherPlaces) => null;

    /// <summary>The cells at the rows, in that order, copied. A row below 0 gives a missing cell.</summary>
    public abstract FrameColumn Take(ReadOnlySpan<int> rows);

    /// <summary>What numbers rows by the values of columns of this type.</summary>
    public abstract FrameGrouper.Key NewGroupKey();

    /// <summary>What counts the different values of columns of this type in each group.</summary>
    public abstract FrameSummariser NewDistinctCounter();

    /// <summary>What keeps the first value of each group, or the last.</summary>
    public abstract FrameSummariser NewPicker(bool last);

    /// <summary>What keeps the smallest value of each group, or the largest. NaN beats every number either way.</summary>
    public abstract FrameSummariser NewExtreme(bool largest, Comparison<SExprBase> compare);

    /// <summary>The same cells under another name.</summary>
    public abstract FrameColumn Named(string name);

    public abstract bool IsMissing(int row);

    /// <summary>Whether two cells hold the same value, or are both missing.</summary>
    public abstract bool SameCell(int row, int other);

    public abstract int CellHash(int row);

    /// <summary>Whether another column of this length holds equal values, cell for cell.</summary>
    public virtual bool SameCells(FrameColumn other)
    {
        for (var row = 0; row < Length; row++)
            if (!Sequences.AreEqual(this[row], other[row])) return false;
        return true;
    }

    /// <summary>Whether nothing that a cell holds can be changed. Only a column of any type can hold such a thing.</summary>
    public virtual bool IsImmutable => true;

    /// <summary>Makes a column of the values, typed by what they are.</summary>
    public static FrameColumn Of(string name, IReadOnlyList<SExprBase> values) => TypeOf(values) switch
    {
        FrameType.Int => Typed(name, FrameType.Int, values, v => v is IntValue i ? i.Value : ((ByteValue)v).Value, BoxInt),
        FrameType.Double => Typed(name, FrameType.Double, values, ToDouble, BoxDouble),
        FrameType.Decimal => Typed(name, FrameType.Decimal, values, ToDecimal, BoxDecimal),
        FrameType.String => Typed(name, FrameType.String, values, v => ((StringValue)v).Value, BoxString),
        FrameType.Bool => Typed(name, FrameType.Bool, values, v => ((BooleanValue)v).Value, BoxBool),
        FrameType.Date => DatesOf(name, values),
        _ => new AnyColumn(name, values.ToArray())
    };

    /// <summary>A column that holds each value as it is, whatever type it could be given.</summary>
    public static FrameColumn Any(string name, SExprBase[] cells) => new AnyColumn(name, cells);

    // A column of cells that are already of its type. A missing cell is marked, and what is in its place is not read.
    public static FrameColumn Ints(string name, long[] cells, bool[]? missing) =>
        new TypedColumn<long>(name, FrameType.Int, cells, missing, BoxInt);

    public static FrameColumn Doubles(string name, double[] cells, bool[]? missing) =>
        new TypedColumn<double>(name, FrameType.Double, cells, missing, BoxDouble);

    public static FrameColumn Decimals(string name, decimal[] cells, bool[]? missing) =>
        new TypedColumn<decimal>(name, FrameType.Decimal, cells, missing, BoxDecimal);

    public static FrameColumn Strings(string name, string[] cells, bool[]? missing) =>
        new TypedColumn<string>(name, FrameType.String, cells, missing, BoxString);

    public static FrameColumn Bools(string name, bool[] cells, bool[]? missing) =>
        new TypedColumn<bool>(name, FrameType.Bool, cells, missing, BoxBool);

    /// <summary>A column of dates, which gives them back as DateOnly where <paramref name="days"/>.</summary>
    public static FrameColumn Dates(string name, DateTime[] cells, bool[]? missing, bool days) =>
        new TypedColumn<DateTime>(name, FrameType.Date, cells, missing, days ? BoxDay : BoxTime);

    private static readonly Func<long, SExprBase> BoxInt = Numbers.Int;
    private static readonly Func<double, SExprBase> BoxDouble = v => new DoubleValue(v);
    private static readonly Func<decimal, SExprBase> BoxDecimal = v => new DecimalValue(v);
    private static readonly Func<string, SExprBase> BoxString = v => new StringValue(v);
    private static readonly Func<bool, SExprBase> BoxBool = v => v ? BooleanValue.True : BooleanValue.False;
    private static readonly Func<DateTime, SExprBase> BoxDay = v => new DotNetObject(DateOnly.FromDateTime(v));
    private static readonly Func<DateTime, SExprBase> BoxTime = v => new DotNetObject(v);

    // The one type that every value that is not nil fits.
    private static FrameType TypeOf(IReadOnlyList<SExprBase> values)
    {
        FrameType? found = null;
        foreach (var value in values)
        {
            FrameType next;
            switch (value)
            {
                case NilValue: continue;
                case IntValue or ByteValue: next = FrameType.Int; break;
                case DoubleValue or FloatValue: next = FrameType.Double; break;
                case DecimalValue: next = FrameType.Decimal; break;
                case StringValue: next = FrameType.String; break;
                case BooleanValue: next = FrameType.Bool; break;
                case DotNetObject { Value: DateTime or DateOnly }: next = FrameType.Date; break;
                default: return FrameType.Any;
            }

            found = FrameTypes.Unify(found, next);
            if (found == FrameType.Any) break;
        }

        return found ?? FrameType.Any;
    }

    private static double ToDouble(SExprBase value) => value switch
    {
        DoubleValue d => d.Value,
        FloatValue f => f.Value,
        IntValue i => i.Value,
        _ => ((ByteValue)value).Value
    };

    private static decimal ToDecimal(SExprBase value) => value switch
    {
        DecimalValue d => d.Value,
        IntValue i => i.Value,
        _ => ((ByteValue)value).Value
    };

    // A column of DateOnly gives DateOnly back. One with any DateTime is of DateTime.
    private static FrameColumn DatesOf(string name, IReadOnlyList<SExprBase> values)
    {
        var days = values.All(v => v is NilValue or DotNetObject { Value: DateOnly });
        return Typed(name, FrameType.Date, values,
            v => ((DotNetObject)v).Value is DateOnly day ? day.ToDateTime(default) : (DateTime)((DotNetObject)v).Value,
            days ? BoxDay : BoxTime);
    }

    private static FrameColumn Typed<T>(string name, FrameType type, IReadOnlyList<SExprBase> values,
        Func<SExprBase, T> read, Func<T, SExprBase> box)
    {
        var cells = new T[values.Count];
        bool[]? missing = null;
        for (var i = 0; i < cells.Length; i++)
            if (values[i] is NilValue) (missing ??= new bool[cells.Length])[i] = true;
            else cells[i] = read(values[i]);
        return new TypedColumn<T>(name, type, cells, missing, box);
    }

    /// <summary>A column of cells of one .NET type, which kernels read as spans.</summary>
    internal sealed class TypedColumn<T>(string name, FrameType type, ReadOnlyMemory<T> cells, ReadOnlyMemory<bool> missing,
        Func<T, SExprBase> box) : FrameColumn(name, type)
    {
        public ReadOnlySpan<T> Cells => cells.Span;

        /// <summary>Which cells are missing, or empty if none is.</summary>
        public ReadOnlySpan<bool> Missing => missing.Span;

        /// <summary>For a column of dates, whether they are DateOnly.</summary>
        public bool Days => ReferenceEquals(box, BoxDay);

        public override ReadOnlySpan<bool> Marks => missing.Span;

        public override int Length => cells.Length;

        public override FrameColumn Repeat(int count)
        {
            var repeated = new T[count];
            Array.Fill(repeated, cells.Span[0]);
            bool[]? marks = null;
            if (IsMissing(0)) Array.Fill(marks = new bool[count], true);
            return new TypedColumn<T>(Name, Type, repeated, marks, box);
        }

        public override FrameColumn? Merge(FrameColumn other, int[] places, int[] otherPlaces)
        {
            if (other is not TypedColumn<T> typed || typed.Type != Type || typed.Days != Days) return null;
            var length = places.Length + otherPlaces.Length;
            var merged = new T[length];
            bool[]? marks = null;
            Put(this, places);
            Put(typed, otherPlaces);
            return marks is not null && !marks.AsSpan().Contains(false)
                ? null
                : new TypedColumn<T>(Name, Type, merged, marks, box);

            void Put(TypedColumn<T> from, int[] at)
            {
                var source = from.Cells;
                for (var i = 0; i < at.Length; i++)
                    if (!from.IsMissing(i)) merged[at[i]] = source[i];
                    else (marks ??= new bool[length])[at[i]] = true;
            }
        }

        public override SExprBase this[int row] => IsMissing(row) ? NilValue.Instance : box(cells.Span[row]);

        public override bool IsMissing(int row) => !missing.IsEmpty && missing.Span[row];

        /// <summary>A column of the same kind as this one, of other cells.</summary>
        public FrameColumn With(T[] other, bool[]? otherMissing) =>
            new TypedColumn<T>(Name, Type, other, otherMissing, box);

        public override FrameGrouper.Key NewGroupKey() => new FrameGrouper.Key<T>();

        public override FrameSummariser NewDistinctCounter() => new FrameSummariser.Distinct<T>();

        public override FrameSummariser NewPicker(bool last) => new FrameSummariser.Keep<T>(this, (_, _) => last);

        public override FrameSummariser NewExtreme(bool largest, Comparison<SExprBase> compare)
        {
            var sign = largest ? 1 : -1;
            Func<T, T, bool> replaces = this switch
            {
                TypedColumn<double> => (Func<T, T, bool>)(object)(Func<double, double, bool>)((value, held) =>
                    double.IsNaN(value) || !double.IsNaN(held) && value.CompareTo(held) * sign > 0),
                TypedColumn<string> => (Func<T, T, bool>)(object)(Func<string, string, bool>)((value, held) =>
                    StringComparer.InvariantCulture.Compare(value, held) * sign > 0),
                _ => (value, held) => Comparer<T>.Default.Compare(value, held) * sign > 0
            };
            FrameSummariser.Keep<T>.Best? best = this switch
            {
                TypedColumn<double> => (FrameSummariser.Keep<T>.Best)(object)(FrameSummariser.Keep<double>.Best)(
                    values => FrameSimd.Extreme(values, largest)),
                // No vector of longs is faster than this loop: neither Arm nor AVX2 has a largest of two longs.
                TypedColumn<long> => (FrameSummariser.Keep<T>.Best)(object)(FrameSummariser.Keep<long>.Best)(
                    largest ? Largest : Smallest),
                _ => null
            };
            return new FrameSummariser.Keep<T>(this, replaces, best);
        }

        private static long Largest(ReadOnlySpan<long> values)
        {
            var held = long.MinValue;
            foreach (var value in values) held = Math.Max(held, value);
            return held;
        }

        private static long Smallest(ReadOnlySpan<long> values)
        {
            var held = long.MaxValue;
            foreach (var value in values) held = Math.Min(held, value);
            return held;
        }

        public override FrameColumn Slice(int start, int count) => new TypedColumn<T>(Name, Type,
            cells.Slice(start, count), missing.IsEmpty ? missing : missing.Slice(start, count), box);

        public override FrameColumn Take(ReadOnlySpan<int> rows)
        {
            var taken = new T[rows.Length];
            var from = cells.Span;
            for (var i = 0; i < rows.Length; i++)
                if (rows[i] >= 0) taken[i] = from[rows[i]];
            return new TypedColumn<T>(Name, Type, taken, TakeMissing(rows), box);
        }

        private bool[]? TakeMissing(ReadOnlySpan<int> rows)
        {
            var from = missing.Span;
            bool[]? taken = null;
            for (var i = 0; i < rows.Length; i++)
                if (rows[i] < 0 || !from.IsEmpty && from[rows[i]]) (taken ??= new bool[rows.Length])[i] = true;
            return taken;
        }

        public override FrameColumn Named(string name) => new TypedColumn<T>(name, Type, cells, missing, box);

        public override bool SameCell(int row, int other) => IsMissing(row) || IsMissing(other)
            ? IsMissing(row) && IsMissing(other)
            : EqualityComparer<T>.Default.Equals(cells.Span[row], cells.Span[other]);

        // Columns of one kind are compared without making a value of any cell.
        public override bool SameCells(FrameColumn other)
        {
            if (other is not TypedColumn<T> typed || typed.Days != Days) return base.SameCells(other);
            for (var row = 0; row < Length; row++)
                if (IsMissing(row) != typed.IsMissing(row)
                    || !IsMissing(row) && !EqualityComparer<T>.Default.Equals(cells.Span[row], typed.Cells[row]))
                    return false;
            return true;
        }

        public override int CellHash(int row) => IsMissing(row) ? 0 : EqualityComparer<T>.Default.GetHashCode(cells.Span[row]!);
    }

    private sealed class AnyColumn(string name, ReadOnlyMemory<SExprBase> cells) : FrameColumn(name, FrameType.Any)
    {
        private bool? _immutable;

        public override int Length => cells.Length;
        public override SExprBase this[int row] => cells.Span[row];

        public override int Present()
        {
            var count = 0;
            foreach (var cell in cells.Span)
                if (cell is not NilValue) count++;
            return count;
        }

        public override FrameColumn Repeat(int count)
        {
            var repeated = new SExprBase[count];
            Array.Fill(repeated, cells.Span[0]);
            return new AnyColumn(Name, repeated);
        }
        public override FrameColumn Slice(int start, int count) => new AnyColumn(Name, cells.Slice(start, count));
        public override FrameColumn Named(string name) => new AnyColumn(name, cells);
        public override bool IsMissing(int row) => cells.Span[row] is NilValue;
        public override bool SameCell(int row, int other) => cells.Span[row].Equals(cells.Span[other]);
        public override FrameGrouper.Key NewGroupKey() => new FrameGrouper.AnyKey();
        public override FrameSummariser NewDistinctCounter() => new FrameSummariser.Distinct<SExprBase>();
        public override FrameSummariser NewPicker(bool last) => new FrameSummariser.KeepAny((_, _) => last);

        public override FrameSummariser NewExtreme(bool largest, Comparison<SExprBase> compare) =>
            new FrameSummariser.KeepAny((value, held) => Evaluator.IsNotANumber(value)
                || !Evaluator.IsNotANumber(held) && compare(value, held) * (largest ? 1 : -1) > 0);
        public override int CellHash(int row) => cells.Span[row].GetHashCode();

        public override FrameColumn Take(ReadOnlySpan<int> rows)
        {
            var taken = new SExprBase[rows.Length];
            var from = cells.Span;
            for (var i = 0; i < rows.Length; i++) taken[i] = rows[i] >= 0 ? from[rows[i]] : NilValue.Instance;
            return new AnyColumn(Name, taken);
        }

        public override bool IsImmutable => _immutable ??= AllImmutable();

        private bool AllImmutable()
        {
            foreach (var cell in cells.Span)
                if (!Evaluator.IsImmutable(cell)) return false;
            return true;
        }
    }
}
