using System.Numerics;

namespace Lispish;

internal enum FrameArithmetic { Add, Subtract, Multiply, Divide }

internal enum FrameComparison { Equal, NotEqual, Less, Greater, AtMost, AtLeast }

/// <summary>
/// The loops that work out an expression over whole columns. The types of the columns are looked at once, and then each
/// loop runs over spans of one type, with no value boxed. Each gives null for columns it has no loop for, which are then
/// worked out a row at a time, as is anything that must be, such as an int that overflows. A column of one cell, where
/// the other has more, is a value that every row has. The loops themselves are in FrameSimd.cs.
/// </summary>
internal static class FrameKernels
{
    public static FrameColumn? Arithmetic(FrameArithmetic op, FrameColumn a, FrameColumn b)
    {
        if (!a.Type.IsNumeric() || !b.Type.IsNumeric()) return null;
        if (a.Type == FrameType.Decimal && b.Type == FrameType.Double || a.Type == FrameType.Double && b.Type == FrameType.Decimal)
            return null;

        var length = Rows(a, b);
        var missing = Missing(a, b, length);
        if (a.Type == FrameType.Double || b.Type == FrameType.Double)
        {
            var result = Unset<double>(length);
            FrameSimd.Arithmetic(op, ToDoubles(a), ToDoubles(b), result);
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
                if (y[y.Length == length ? i : 0] == 0 && (missing is null || !missing[i])) throw new DivideByZeroException();
            var result = Unset<double>(length);
            FrameSimd.Arithmetic(op, ToDoubles(a), ToDoubles(b), result);
            return FrameColumn.Doubles("", result, missing);
        }

        var ints = Unset<long>(length);
        var fits = op switch
        {
            FrameArithmetic.Add => FrameSimd.Add(x, y, ints),
            FrameArithmetic.Subtract => FrameSimd.Subtract(x, y, ints),
            _ => Multiply(x, y, ints)
        };
        return fits ? FrameColumn.Ints("", ints, missing) : null;
    }

    // An array whose every cell is about to be written, so need not be cleared first.
    private static T[] Unset<T>(int length) => GC.AllocateUninitializedArray<T>(length);

    private static int Rows(FrameColumn a, FrameColumn b) => a.Length == 1 ? b.Length : a.Length;

    // One at a time: no processor this runs on multiplies two longs in a vector and says whether the result fits.
    private static bool Multiply(ReadOnlySpan<long> a, ReadOnlySpan<long> b, Span<long> result)
    {
        var (one, other) = (a.Length != result.Length, b.Length != result.Length);
        for (var i = 0; i < result.Length; i++)
        {
            var high = Math.BigMul(a[one ? 0 : i], b[other ? 0 : i], out var value);
            if (high != value >> 63) return false;
            result[i] = value;
        }

        return true;
    }

    private static void Decimals(
        FrameArithmetic op, ReadOnlySpan<decimal> a, ReadOnlySpan<decimal> b, bool[]? missing, Span<decimal> result)
    {
        var (one, other) = (a.Length != result.Length, b.Length != result.Length);
        for (var i = 0; i < result.Length; i++)
        {
            if (missing is not null && missing[i]) continue;
            var (x, y) = (a[one ? 0 : i], b[other ? 0 : i]);
            result[i] = op switch
            {
                FrameArithmetic.Add => x + y,
                FrameArithmetic.Subtract => x - y,
                FrameArithmetic.Multiply => x * y,
                _ => x / y
            };
        }
    }

    /// <summary>A comparison with a missing value is false, whichever comparison it is.</summary>
    public static FrameColumn? Compare(FrameComparison op, FrameColumn a, FrameColumn b)
    {
        var length = Rows(a, b);
        var result = new bool[length];
        var equality = op is FrameComparison.Equal or FrameComparison.NotEqual;
        switch (a.Type, b.Type)
        {
            case (FrameType.Int, FrameType.Int):
                FrameSimd.Compare(op, Cells<long>(a), Cells<long>(b), result);
                break;
            case (FrameType.Double, FrameType.Double):
                FrameSimd.Compare(op, Cells<double>(a), Cells<double>(b), result);
                break;
            case (FrameType.Int, FrameType.Double):
                Compare(op, Cells<long>(a), Cells<double>(b), result);
                break;
            // One int that a double holds exactly, as in (> :price 10), is compared as that double.
            case (FrameType.Double, FrameType.Int) when b.Length == 1 && length != 1 && IsExact(Cells<long>(b)[0]):
                FrameSimd.Compare(op, Cells<double>(a), [Cells<long>(b)[0]], result);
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
                FrameSimd.Compare<long>(op, Ticks(a), Ticks(b), result);
                break;
            default:
                return null;
        }

        if (Missing(a, b, length) is { } missing) FrameSimd.Clear(result, missing);
        return FrameColumn.Bools("", result, null);
    }

    private static bool IsExact(long value) => value is >= -(1L << 53) and <= 1L << 53;

    // For decimals, which no vector holds.
    private static void Compare<T>(FrameComparison op, ReadOnlySpan<T> a, ReadOnlySpan<T> b, Span<bool> result)
        where T : IComparisonOperators<T, T, bool>
    {
        var (one, other) = (a.Length != result.Length, b.Length != result.Length);
        for (var i = 0; i < result.Length; i++)
        {
            var (x, y) = (a[one ? 0 : i], b[other ? 0 : i]);
            result[i] = op switch
            {
                FrameComparison.Equal => x == y,
                FrameComparison.NotEqual => x != y,
                FrameComparison.Less => x < y,
                FrameComparison.Greater => x > y,
                FrameComparison.AtMost => x <= y,
                _ => x >= y
            };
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
        var (one, other) = (a.Length != result.Length, b.Length != result.Length);
        for (var i = 0; i < result.Length; i++)
            result[i] = Evaluator.CompareExactly(a[one ? 0 : i], b[other ? 0 : i]) switch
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
        var (one, other) = (a.Length != result.Length, b.Length != result.Length);
        for (var i = 0; i < result.Length; i++) result[i] = equal.Equals(a[one ? 0 : i], b[other ? 0 : i]) == wanted;
    }

    /// <summary>Where both of two columns of true and false are true.</summary>
    public static FrameColumn Both(FrameColumn a, FrameColumn b)
    {
        var x = Truths(a);
        var y = Truths(b);
        var result = new bool[x.Length];
        FrameSimd.Both(x, y, result);
        return FrameColumn.Bools("", result, null);
    }

    /// <summary>The opposite of a column of true and false, or null if it is not all of those.</summary>
    public static FrameColumn? Not(FrameColumn column)
    {
        if (Truths(column) is not { IsEmpty: false } cells) return null;
        var result = new bool[cells.Length];
        FrameSimd.Not(cells, result);
        return FrameColumn.Bools("", result, null);
    }

    /// <summary>The cells of a column of true and false with none missing, or an empty span for any other.</summary>
    public static ReadOnlySpan<bool> Truths(FrameColumn column) =>
        column is FrameColumn.TypedColumn<bool> { Missing.IsEmpty: true } typed ? typed.Cells : default;

    private static ReadOnlySpan<T> Cells<T>(FrameColumn column) => ((FrameColumn.TypedColumn<T>)column).Cells;

    // A DateTime also says what kind of time it is, so its ticks are taken out to be compared.
    private static long[] Ticks(FrameColumn column)
    {
        var dates = Cells<DateTime>(column);
        var result = Unset<long>(dates.Length);
        for (var i = 0; i < result.Length; i++) result[i] = dates[i].Ticks;
        return result;
    }

    private static bool Days(FrameColumn column) => ((FrameColumn.TypedColumn<DateTime>)column).Days;

    private static ReadOnlySpan<double> ToDoubles(FrameColumn column)
    {
        if (column is FrameColumn.TypedColumn<double> doubles) return doubles.Cells;
        var ints = Cells<long>(column);
        var result = Unset<double>(ints.Length);
        FrameSimd.ToDoubles(ints, result);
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

    // Where either is missing, or null where neither ever is. A column of one cell marks every row or none.
    private static bool[]? Missing(FrameColumn a, FrameColumn b, int length)
    {
        bool[]? result = null;
        foreach (var column in (ReadOnlySpan<FrameColumn>)[a, b])
        {
            var marks = column.Marks;
            if (!marks.Contains(true)) continue;
            if (column.Length != length)
            {
                result ??= new bool[length];
                Array.Fill(result, true);
            }
            else if (result is null)
            {
                result = marks.ToArray();
            }
            else
            {
                FrameSimd.Either(result, marks, result);
            }
        }

        return result;
    }
}
