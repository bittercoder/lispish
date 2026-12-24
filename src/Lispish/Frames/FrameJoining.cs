using System.Globalization;

namespace Lispish;

/// <summary>The loops of f/append, f/join and the pivots: putting columns end to end, and matching keys.</summary>
internal static class FrameJoining
{
    /// <summary>
    /// One column of the parts end to end, where a part with no column is that many missing cells. Columns of one type
    /// keep it, ints widen to doubles or decimals, and any other mixture keeps each value as it is, in a column of any.
    /// </summary>
    public static FrameColumn Concat(string name, IReadOnlyList<(FrameColumn? Column, int Length)> parts)
    {
        var total = 0;
        FrameType? type = null;
        var mixed = false;
        var days = true;
        foreach (var (column, length) in parts)
        {
            total += length;
            if (column is null || AllMissing(column)) continue;
            if (column is FrameColumn.TypedColumn<DateTime> dates) days &= dates.Days;
            var next = column.Type;
            if (type is null || type == next) type = next;
            else if (type == FrameType.Int && next is FrameType.Double or FrameType.Decimal) type = next;
            else if (next != FrameType.Int || type is not (FrameType.Double or FrameType.Decimal)) mixed = true;
        }

        if (!mixed)
            switch (type)
            {
                case FrameType.Int: return Typed<long>(parts, total, (c, m) => FrameColumn.Ints(name, c, m), null);
                case FrameType.Double:
                    return Typed<double>(parts, total, (c, m) => FrameColumn.Doubles(name, c, m), v => v);
                case FrameType.Decimal:
                    return Typed<decimal>(parts, total, (c, m) => FrameColumn.Decimals(name, c, m), v => v);
                case FrameType.String: return Typed<string>(parts, total, (c, m) => FrameColumn.Strings(name, c, m), null);
                case FrameType.Bool: return Typed<bool>(parts, total, (c, m) => FrameColumn.Bools(name, c, m), null);
                case FrameType.Date:
                    return Typed<DateTime>(parts, total, (c, m) => FrameColumn.Dates(name, c, m, days), null);
            }

        var cells = new SExprBase[total];
        var at = 0;
        foreach (var (column, length) in parts)
            for (var row = 0; row < length; row++)
                cells[at++] = column is null ? NilValue.Instance : column[row];
        return FrameColumn.Any(name, cells);
    }

    private static bool AllMissing(FrameColumn column)
    {
        for (var row = 0; row < column.Length; row++)
            if (!column.IsMissing(row)) return false;
        return true;
    }

    // widen gives a value of T for an int, where ints can be among the parts.
    private static FrameColumn Typed<T>(IReadOnlyList<(FrameColumn? Column, int Length)> parts, int total,
        Func<T[], bool[]?, FrameColumn> make, Func<long, T>? widen)
    {
        var cells = new T[total];
        bool[]? missing = null;
        var at = 0;
        foreach (var (column, length) in parts)
        {
            var typed = column as FrameColumn.TypedColumn<T>;
            var ints = typed is null ? column as FrameColumn.TypedColumn<long> : null;
            for (var row = 0; row < length; row++, at++)
            {
                if (column is null || column.IsMissing(row)) (missing ??= new bool[total])[at] = true;
                else if (typed is not null) cells[at] = typed.Cells[row];
                else cells[at] = widen!(ints!.Cells[row]);
            }
        }

        return make(cells, missing);
    }

    /// <summary>
    /// Two key columns as columns of one type, whose equal cells are the keys that match, or null if they cannot be
    /// matched at all. A cell that nothing can equal, as NaN or a double that no decimal is, is made missing, and a
    /// missing key matches nothing.
    /// </summary>
    public static (FrameColumn Left, FrameColumn Right)? Matchable(FrameColumn left, FrameColumn right)
    {
        var (a, b) = (left.Type, right.Type);
        if (a == b && a is not (FrameType.Double or FrameType.Any)) return (left, right);
        if (a == FrameType.Double && b == FrameType.Double) return (NoNaN(left), NoNaN(right));
        if (a == FrameType.Any || b == FrameType.Any || AllMissing(left) || AllMissing(right))
            return (Boxed(left), Boxed(right));
        if (!IsNumber(a) || !IsNumber(b)) return null;
        if (a == FrameType.Double || b == FrameType.Double)
        {
            var other = a == FrameType.Double ? b : a;
            return other == FrameType.Int
                ? (ToInts(left), ToInts(right))
                : (ToDecimals(left), ToDecimals(right));
        }

        return (ToDecimals(left), ToDecimals(right));
    }

    private static bool IsNumber(FrameType type) => type is FrameType.Int or FrameType.Double or FrameType.Decimal;

    // Each cell as a T, or missing where read says there is none.
    private static FrameColumn Convert<T>(FrameColumn column, Func<int, (bool Ok, T Value)> read,
        Func<T[], bool[]?, FrameColumn> make)
    {
        var cells = new T[column.Length];
        bool[]? missing = null;
        for (var row = 0; row < cells.Length; row++)
        {
            var (ok, value) = column.IsMissing(row) ? (false, default!) : read(row);
            if (ok) cells[row] = value;
            else (missing ??= new bool[cells.Length])[row] = true;
        }

        return make(cells, missing);
    }

    private static FrameColumn NoNaN(FrameColumn column)
    {
        var doubles = (FrameColumn.TypedColumn<double>)column;
        return Convert(column, row => (!double.IsNaN(doubles.Cells[row]), doubles.Cells[row]),
            (c, m) => FrameColumn.Doubles("", c, m));
    }

    private static FrameColumn ToInts(FrameColumn column)
    {
        if (column is not FrameColumn.TypedColumn<double> doubles) return column;
        return Convert(column, row =>
        {
            var d = doubles.Cells[row];
            var whole = d == Math.Floor(d) && d >= long.MinValue && d < long.MaxValue;
            return (whole, whole ? (long)d : 0);
        }, (c, m) => FrameColumn.Ints("", c, m));
    }

    private static FrameColumn ToDecimals(FrameColumn column) => column switch
    {
        FrameColumn.TypedColumn<long> ints =>
            Convert(column, row => (true, (decimal)ints.Cells[row]), (c, m) => FrameColumn.Decimals("", c, m)),
        FrameColumn.TypedColumn<double> doubles => Convert(column, row =>
        {
            var ok = ExactDecimal(doubles.Cells[row], out var value);
            return (ok, value);
        }, (c, m) => FrameColumn.Decimals("", c, m)),
        _ => column
    };

    // The decimal that the double is written as, so that 0.1 matches 0.1M. (A cast would give its binary value,
    // 0.1000000000000000055511151231.)
    private static bool ExactDecimal(double number, out decimal value) =>
        decimal.TryParse(number.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float,
            CultureInfo.InvariantCulture, out value) && (double)value == number;

    // Each value as it is, but for numbers, which are written one way, so that 1, 1.0 and 1M are equal.
    private static FrameColumn Boxed(FrameColumn column)
    {
        var cells = new SExprBase[column.Length];
        for (var row = 0; row < cells.Length; row++)
            cells[row] = column[row] switch
            {
                DoubleValue { Value: double.NaN } => NilValue.Instance,
                DoubleValue d when ExactDecimal(d.Value, out var value) => Number(value),
                DecimalValue d => Number(d.Value),
                ByteValue b => Numbers.Int(b.Value),
                var other => other
            };
        return FrameColumn.Any("", cells);
    }

    private static SExprBase Number(decimal value) =>
        value == Math.Floor(value) && value >= long.MinValue && value <= long.MaxValue
            ? Numbers.Int((long)value)
            : new DecimalValue(value);
}
