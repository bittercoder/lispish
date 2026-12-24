using System.Numerics;

namespace Lispish;

internal enum FrameArithmetic { Add, Subtract, Multiply, Divide }

internal enum FrameComparison { Equal, NotEqual, Less, Greater, AtMost, AtLeast }

/// <summary>
/// The loops that work out an expression over whole columns. The types of the columns are looked at once, and then each
/// loop runs over spans of one type, with no value boxed. Each gives null for columns it has no loop for, which are then
/// worked out a row at a time, as is anything that must be, such as an int that overflows.
/// </summary>
internal static class FrameKernels
{
    public static FrameColumn? Arithmetic(FrameArithmetic op, FrameColumn a, FrameColumn b)
    {
        if (!a.Type.IsNumeric() || !b.Type.IsNumeric()) return null;
        if (a.Type == FrameType.Decimal && b.Type == FrameType.Double || a.Type == FrameType.Double && b.Type == FrameType.Decimal)
            return null;

        var length = a.Length;
        var missing = Missing(a, b);
        if (a.Type == FrameType.Double || b.Type == FrameType.Double)
        {
            var result = new double[length];
            Doubles(op, ToDoubles(a), ToDoubles(b), result);
            return FrameColumn.Doubles("", result, missing);
        }

        if (a.Type == FrameType.Decimal || b.Type == FrameType.Decimal)
        {
            var result = new decimal[length];
            Decimals(op, ToDecimals(a), ToDecimals(b), missing, result);
            return FrameColumn.Decimals("", result, missing);
        }

        var x = Cells<long>(a);
        var y = Cells<long>(b);
        if (op == FrameArithmetic.Divide)
        {
            // Two ints give a double, as a column has no ratios, but dividing by zero is still an error.
            for (var i = 0; i < length; i++)
                if (y[i] == 0 && (missing is null || !missing[i])) throw new DivideByZeroException();
            var result = new double[length];
            Doubles(op, ToDoubles(a), ToDoubles(b), result);
            return FrameColumn.Doubles("", result, missing);
        }

        var ints = new long[length];
        return Ints(op, x, y, ints) ? FrameColumn.Ints("", ints, missing) : null;
    }

    /// <summary>False where a result does not fit a long. What is in place of a missing cell is 0, so it cannot.</summary>
    private static bool Ints(FrameArithmetic op, ReadOnlySpan<long> a, ReadOnlySpan<long> b, Span<long> result)
    {
        long overflow = 0;
        switch (op)
        {
            case FrameArithmetic.Add:
                for (var i = 0; i < result.Length; i++)
                {
                    var value = unchecked(a[i] + b[i]);
                    overflow |= (a[i] ^ value) & (b[i] ^ value);
                    result[i] = value;
                }

                break;
            case FrameArithmetic.Subtract:
                for (var i = 0; i < result.Length; i++)
                {
                    var value = unchecked(a[i] - b[i]);
                    overflow |= (a[i] ^ b[i]) & (a[i] ^ value);
                    result[i] = value;
                }

                break;
            default:
                for (var i = 0; i < result.Length; i++)
                {
                    var high = Math.BigMul(a[i], b[i], out var value);
                    if (high != value >> 63) return false;
                    result[i] = value;
                }

                break;
        }

        return overflow >= 0;
    }

    private static void Doubles(FrameArithmetic op, ReadOnlySpan<double> a, ReadOnlySpan<double> b, Span<double> result)
    {
        switch (op)
        {
            case FrameArithmetic.Add:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] + b[i];
                break;
            case FrameArithmetic.Subtract:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] - b[i];
                break;
            case FrameArithmetic.Multiply:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] * b[i];
                break;
            default:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] / b[i];
                break;
        }
    }

    private static void Decimals(
        FrameArithmetic op, ReadOnlySpan<decimal> a, ReadOnlySpan<decimal> b, bool[]? missing, Span<decimal> result)
    {
        for (var i = 0; i < result.Length; i++)
        {
            if (missing is not null && missing[i]) continue;
            result[i] = op switch
            {
                FrameArithmetic.Add => a[i] + b[i],
                FrameArithmetic.Subtract => a[i] - b[i],
                FrameArithmetic.Multiply => a[i] * b[i],
                _ => a[i] / b[i]
            };
        }
    }

    /// <summary>A comparison with a missing value is false, whichever comparison it is.</summary>
    public static FrameColumn? Compare(FrameComparison op, FrameColumn a, FrameColumn b)
    {
        var result = new bool[a.Length];
        var equality = op is FrameComparison.Equal or FrameComparison.NotEqual;
        switch (a.Type, b.Type)
        {
            case (FrameType.Int, FrameType.Int):
                Compare(op, Cells<long>(a), Cells<long>(b), result);
                break;
            case (FrameType.Double, FrameType.Double):
                Compare(op, Cells<double>(a), Cells<double>(b), result);
                break;
            case (FrameType.Int, FrameType.Double):
                Compare(op, Cells<long>(a), Cells<double>(b), result);
                break;
            case (FrameType.Double, FrameType.Int):
                Compare(Mirrored(op), Cells<long>(b), Cells<double>(a), result);
                break;
            case (FrameType.Decimal, FrameType.Decimal or FrameType.Int):
            case (FrameType.Int, FrameType.Decimal):
                Compare<decimal>(op, ToDecimals(a), ToDecimals(b), result);
                break;
            case (FrameType.String, FrameType.String) when equality:
                Equal(op, Cells<string>(a), Cells<string>(b), result);
                break;
            case (FrameType.Bool, FrameType.Bool) when equality:
                Equal(op, Cells<bool>(a), Cells<bool>(b), result);
                break;
            case (FrameType.Date, FrameType.Date) when Days(a) == Days(b):
                Compare<long>(op, Ticks(a), Ticks(b), result);
                break;
            default:
                return null;
        }

        if (Missing(a, b) is { } missing)
            for (var i = 0; i < result.Length; i++)
                result[i] &= !missing[i];
        return FrameColumn.Bools("", result, null);
    }

    // For numbers and dates, whose own operators say what a NaN is: unequal to everything.
    private static void Compare<T>(FrameComparison op, ReadOnlySpan<T> a, ReadOnlySpan<T> b, Span<bool> result)
        where T : IComparisonOperators<T, T, bool>
    {
        switch (op)
        {
            case FrameComparison.Equal:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] == b[i];
                break;
            case FrameComparison.NotEqual:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] != b[i];
                break;
            case FrameComparison.Less:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] < b[i];
                break;
            case FrameComparison.Greater:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] > b[i];
                break;
            case FrameComparison.AtMost:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] <= b[i];
                break;
            default:
                for (var i = 0; i < result.Length; i++) result[i] = a[i] >= b[i];
                break;
        }
    }

    // What the same comparison is with its sides the other way round.
    private static FrameComparison Mirrored(FrameComparison op) => op switch
    {
        FrameComparison.Less => FrameComparison.Greater,
        FrameComparison.Greater => FrameComparison.Less,
        FrameComparison.AtMost => FrameComparison.AtLeast,
        FrameComparison.AtLeast => FrameComparison.AtMost,
        _ => op
    };

    // By exact value, as the core compares them, and not by first rounding the int to a double.
    private static void Compare(FrameComparison op, ReadOnlySpan<long> a, ReadOnlySpan<double> b, Span<bool> result)
    {
        var less = op is FrameComparison.NotEqual or FrameComparison.Less or FrameComparison.AtMost;
        var same = op is FrameComparison.Equal or FrameComparison.AtMost or FrameComparison.AtLeast;
        var more = op is FrameComparison.NotEqual or FrameComparison.Greater or FrameComparison.AtLeast;
        var unordered = op is FrameComparison.NotEqual; // where either is NaN
        for (var i = 0; i < result.Length; i++)
            result[i] = Evaluator.CompareExactly(a[i], b[i]) switch
            {
                null => unordered,
                < 0 => less,
                0 => same,
                _ => more
            };
    }

    private static void Equal<T>(FrameComparison op, ReadOnlySpan<T> a, ReadOnlySpan<T> b, Span<bool> result)
    {
        var wanted = op == FrameComparison.Equal;
        var equal = EqualityComparer<T>.Default;
        for (var i = 0; i < result.Length; i++) result[i] = equal.Equals(a[i], b[i]) == wanted;
    }

    /// <summary>Where both of two columns of true and false are true.</summary>
    public static FrameColumn Both(FrameColumn a, FrameColumn b)
    {
        var x = Truths(a);
        var y = Truths(b);
        var result = new bool[x.Length];
        for (var i = 0; i < result.Length; i++) result[i] = x[i] & y[i];
        return FrameColumn.Bools("", result, null);
    }

    /// <summary>The opposite of a column of true and false, or null if it is not all of those.</summary>
    public static FrameColumn? Not(FrameColumn column)
    {
        if (Truths(column) is not { IsEmpty: false } cells) return null;
        var result = new bool[cells.Length];
        for (var i = 0; i < result.Length; i++) result[i] = !cells[i];
        return FrameColumn.Bools("", result, null);
    }

    /// <summary>The cells of a column of true and false with none missing, or an empty span for any other.</summary>
    public static ReadOnlySpan<bool> Truths(FrameColumn column) =>
        column is FrameColumn.TypedColumn<bool> { Missing.IsEmpty: true } typed ? typed.Cells : default;

    private static ReadOnlySpan<T> Cells<T>(FrameColumn column) => ((FrameColumn.TypedColumn<T>)column).Cells;

    private static long[] Ticks(FrameColumn column)
    {
        var dates = Cells<DateTime>(column);
        var result = new long[dates.Length];
        for (var i = 0; i < result.Length; i++) result[i] = dates[i].Ticks;
        return result;
    }

    private static bool Days(FrameColumn column) => ((FrameColumn.TypedColumn<DateTime>)column).Days;

    private static ReadOnlySpan<double> ToDoubles(FrameColumn column)
    {
        if (column is FrameColumn.TypedColumn<double> doubles) return doubles.Cells;
        var ints = Cells<long>(column);
        var result = new double[ints.Length];
        for (var i = 0; i < result.Length; i++) result[i] = ints[i];
        return result;
    }

    private static ReadOnlySpan<decimal> ToDecimals(FrameColumn column)
    {
        if (column is FrameColumn.TypedColumn<decimal> decimals) return decimals.Cells;
        var ints = Cells<long>(column);
        var result = new decimal[ints.Length];
        for (var i = 0; i < result.Length; i++) result[i] = ints[i];
        return result;
    }

    private static bool[]? Missing(FrameColumn a, FrameColumn b)
    {
        bool[]? result = null;
        foreach (var column in (ReadOnlySpan<FrameColumn>)[a, b])
            for (var i = 0; i < column.Length; i++)
                if (column.IsMissing(i)) (result ??= new bool[column.Length])[i] = true;
        return result;
    }
}
