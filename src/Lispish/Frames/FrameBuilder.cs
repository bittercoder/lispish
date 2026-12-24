using System.Globalization;

namespace Lispish;

/// <summary>
/// What the cells of a column of text are, told a cell at a time, so that the column need not be held to type it: the
/// type it is inferred to have, unless it is given one, and whether its dates are all without a time.
/// </summary>
internal sealed class ColumnSurvey(FrameType? given)
{
    private bool _any, _empty;
    private bool _ints = true, _reals = true, _bools = true, _dates = true, _days = true;

    /// <summary>Whether anything about the column is told by its cells.</summary>
    public bool NeedsCells => given is null or FrameType.Date;

    public void Add(string? cell)
    {
        if (cell is null || !NeedsCells) return;
        if (cell.Length == 0)
        {
            _empty = true;
            return;
        }

        var text = cell.AsSpan().Trim();
        _any = true;
        if (given is null)
        {
            if (_ints) _ints = FrameText.IsInteger(text);
            // While every cell is an int, each is a number too.
            if (_reals && !_ints) _reals = FrameText.IsNumberText(text);
            if (_bools) _bools = bool.TryParse(text, out _);
        }

        if (!_dates) return;
        _dates = FrameText.TryDate(text, out _, out var day);
        _days &= !_dates || day;
    }

    /// <summary>The type of the column, or any where it has no values at all.</summary>
    public FrameType Type => given
        ?? (!_any ? _empty ? FrameType.String : FrameType.Any
            : _ints ? FrameType.Int : _reals ? FrameType.Double : _bools ? FrameType.Bool : _dates ? FrameType.Date
            : FrameType.String);

    public ColumnBuilder NewBuilder(string name, int capacity = 4) => ColumnBuilder.Of(name, Type, _days, capacity);
}

/// <summary>Makes a column of one type from the text of its cells, which are given one at a time.</summary>
internal abstract class ColumnBuilder
{
    private delegate bool Reader<T>(ReadOnlySpan<char> text, out T value);

    /// <summary>Adds a cell, which is null where it is missing, or returns false where it is not of the type.</summary>
    public abstract bool Add(string? cell);

    public abstract FrameColumn Build();

    /// <summary>
    /// What builds a column of a type, where one of any type is of missing cells. <paramref name="days"/> says whether
    /// dates are all without a time, or is null where that is to be told by the cells.
    /// </summary>
    public static ColumnBuilder Of(string name, FrameType type, bool? days, int capacity)
    {
        switch (type)
        {
            case FrameType.Int:
                return new Typed<long>(capacity, false, (ReadOnlySpan<char> t, out long v) =>
                        long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v),
                    (cells, missing) => FrameColumn.Ints(name, cells, missing));
            case FrameType.Double:
                return new Typed<double>(capacity, false, (ReadOnlySpan<char> t, out double v) =>
                        double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v),
                    (cells, missing) => FrameColumn.Doubles(name, cells, missing));
            case FrameType.Decimal:
                return new Typed<decimal>(capacity, false, (ReadOnlySpan<char> t, out decimal v) =>
                        decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v),
                    (cells, missing) => FrameColumn.Decimals(name, cells, missing));
            case FrameType.Bool:
                return new Typed<bool>(capacity, false, (ReadOnlySpan<char> t, out bool v) => bool.TryParse(t, out v),
                    (cells, missing) => FrameColumn.Bools(name, cells, missing));
            case FrameType.Date:
                var all = days ?? true;
                return new Typed<DateTime>(capacity, false, (ReadOnlySpan<char> t, out DateTime v) =>
                {
                    if (!FrameText.TryDate(t, out v, out var day)) return false;
                    if (days is null) all &= day;
                    return true;
                }, (cells, missing) => FrameColumn.Dates(name, cells, missing, all));
            case FrameType.String:
                return new Typed<string>(capacity, true, (ReadOnlySpan<char> _, out string v) =>
                    {
                        v = "";
                        return true;
                    },
                    (cells, missing) => FrameColumn.Strings(name, cells, missing));
            default:
                return new Missing(name);
        }
    }

    // Text is kept as it is, with any space around it, and may be empty. Other types take neither.
    private sealed class Typed<T>(int capacity, bool text, Reader<T> read, Func<T[], bool[]?, FrameColumn> make)
        : ColumnBuilder
    {
        private T[] _cells = new T[capacity];
        private bool[]? _missing;
        private int _count;

        public override bool Add(string? cell)
        {
            if (_count == _cells.Length)
            {
                Array.Resize(ref _cells, Math.Max(4, _count * 2));
                if (_missing is not null) Array.Resize(ref _missing, _cells.Length);
            }

            if (text && cell is not null) _cells[_count] = (T)(object)cell;
            else if (cell is not { Length: > 0 }) (_missing ??= new bool[_cells.Length])[_count] = true;
            else if (!read(cell.AsSpan().Trim(), out _cells[_count])) return false;
            _count++;
            return true;
        }

        public override FrameColumn Build()
        {
            if (_count < _cells.Length)
            {
                Array.Resize(ref _cells, _count);
                if (_missing is not null) Array.Resize(ref _missing, _count);
            }

            return make(_cells, _missing);
        }
    }

    private sealed class Missing(string name) : ColumnBuilder
    {
        private int _count;

        public override bool Add(string? cell)
        {
            _count++;
            return cell is null;
        }

        public override FrameColumn Build()
        {
            var cells = new SExprBase[_count];
            Array.Fill(cells, NilValue.Instance);
            return FrameColumn.Any(name, cells);
        }
    }
}
