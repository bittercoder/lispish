using System.Numerics;

namespace Lispish;

internal enum FrameArithmetic { Add, Subtract, Multiply, Divide }

internal enum FrameComparison { Equal, NotEqual, Less, Greater, AtMost, AtLeast }

/// <summary>The functions of the language's that have a loop over columns.</summary>
internal enum FrameFunction
{
    Inc, Dec, Abs, Quot, Rem, Mod, Min, Max, Double, Int, IsZero, IsPositive, IsNegative, IsEven, IsOdd
}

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
        var missing = Missing(length, a, b);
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

    /// <summary>
    /// A function of numbers over whole columns, giving what calling it for each row gives. Null where only that can:
    /// for anything but numbers, a result that no cell of its type holds, a division of ints by zero, and a column with
    /// no value in any row, which is of any type.
    /// </summary>
    public static FrameColumn? Function(FrameFunction function, FrameColumn[] args)
    {
        var fits = function switch
        {
            FrameFunction.Quot or FrameFunction.Rem or FrameFunction.Mod => args.Length == 2,
            FrameFunction.Min or FrameFunction.Max => args.Length > 1,
            _ => args.Length == 1
        };
        if (!fits) return null;

        var (length, doubles, decimals) = (0, false, false);
        foreach (var arg in args)
        {
            if (!arg.Type.IsNumeric()) return null;
            length = Math.Max(length, arg.Length);
            doubles |= arg.Type == FrameType.Double;
            decimals |= arg.Type == FrameType.Decimal;
        }

        if (length == 0 || doubles && decimals) return null;
        // A test is false of a missing value, as a comparison is, so these always give bools.
        switch (function)
        {
            case FrameFunction.IsZero: return Compare(FrameComparison.Equal, args[0], Zero);
            case FrameFunction.IsPositive: return Compare(FrameComparison.Greater, args[0], Zero);
            case FrameFunction.IsNegative: return Compare(FrameComparison.Less, args[0], Zero);
            case FrameFunction.IsEven: return Parity(args[0], even: true);
            case FrameFunction.IsOdd: return Parity(args[0], even: false);
        }

        var missing = Missing(length, args);
        if (missing is not null && !missing.AsSpan().Contains(false)) return null;

        return function switch
        {
            FrameFunction.Inc => Step(FrameArithmetic.Add, args[0]),
            FrameFunction.Dec => Step(FrameArithmetic.Subtract, args[0]),
            FrameFunction.Abs => Absolute(args[0], missing),
            FrameFunction.Quot or FrameFunction.Rem or FrameFunction.Mod =>
                Divisions(function, args[0], args[1], length, missing),
            FrameFunction.Double => AsDouble(args[0], missing),
            FrameFunction.Int => AsInt(args[0], missing),
            _ => Extremes(function == FrameFunction.Max, args, length, missing)
        };
    }

    private static FrameColumn? Step(FrameArithmetic op, FrameColumn column)
    {
        try
        {
            return Arithmetic(op, column, FrameColumn.Ints("", [1], null));
        }
        catch (OverflowException)
        {
            // Of a decimal, which the function says in its own words.
            return null;
        }
    }

    private static FrameColumn? Absolute(FrameColumn column, bool[]? missing)
    {
        switch (column.Type)
        {
            case FrameType.Int:
                var ints = Unset<long>(column.Length);
                return FrameSimd.Absolute(Cells<long>(column), ints) ? FrameColumn.Ints("", ints, missing) : null;
            case FrameType.Double:
                var doubles = Unset<double>(column.Length);
                FrameSimd.Absolute(Cells<double>(column), doubles);
                return FrameColumn.Doubles("", doubles, missing);
            default:
                var cells = Cells<decimal>(column);
                var result = new decimal[cells.Length];
                for (var i = 0; i < result.Length; i++) result[i] = cells[i] < 0 ? -cells[i] : cells[i];
                return FrameColumn.Decimals("", result, missing);
        }
    }

    // One at a time, as no processor divides ints in a vector. Decimals are left to the functions, as quot gives a
    // double of them.
    private static FrameColumn? Divisions(
        FrameFunction function, FrameColumn a, FrameColumn b, int length, bool[]? missing)
    {
        if (a.Type == FrameType.Decimal || b.Type == FrameType.Decimal) return null;
        var (one, other) = (a.Length != length, b.Length != length);

        if (a.Type == FrameType.Double || b.Type == FrameType.Double)
        {
            var x = ToDoubles(a);
            var y = ToDoubles(b);
            var result = Unset<double>(length);
            for (var i = 0; i < length; i++)
            {
                var (dividend, divisor) = (x[one ? 0 : i], y[other ? 0 : i]);
                var quotient = Math.Truncate(dividend / divisor);
                if (function == FrameFunction.Quot)
                {
                    result[i] = quotient;
                    continue;
                }

                // As rem and mod are written: what is left after quot, which mod gives the sign of the divisor.
                var left = dividend - divisor * quotient;
                if (function == FrameFunction.Mod && left != 0 && left < 0 != divisor < 0) left += divisor;
                result[i] = left;
            }

            return FrameColumn.Doubles("", result, missing);
        }

        var dividends = Cells<long>(a);
        var divisors = Cells<long>(b);
        var ints = new long[length];
        for (var i = 0; i < length; i++)
        {
            if (missing is not null && missing[i]) continue;
            var (x, y) = (dividends[one ? 0 : i], divisors[other ? 0 : i]);
            if (y == 0) return null;
            // .NET will not divide the smallest long by -1, whose quotient is not a long and whose remainder is 0.
            if (y == -1)
            {
                if (function != FrameFunction.Quot) continue;
                if (x == long.MinValue) return null;
            }

            if (function == FrameFunction.Quot)
            {
                ints[i] = x / y;
                continue;
            }

            var left = x % y;
            if (function == FrameFunction.Mod && left != 0 && left < 0 != y < 0) left += y;
            ints[i] = left;
        }

        return FrameColumn.Ints("", ints, missing);
    }

    private static readonly FrameColumn Zero = FrameColumn.Ints("", [0], null);

    // Decimals are left to even? and odd?, which go by a double of what quot gives.
    private static FrameColumn? Parity(FrameColumn column, bool even)
    {
        var result = new bool[column.Length];
        if (column.Type == FrameType.Int)
        {
            var cells = Cells<long>(column);
            for (var i = 0; i < result.Length; i++) result[i] = (cells[i] & 1) == 0 == even;
        }
        else if (column.Type == FrameType.Double)
        {
            var cells = Cells<double>(column);
            for (var i = 0; i < result.Length; i++)
                result[i] = cells[i] - 2 * Math.Truncate(cells[i] / 2) == 0 == even;
        }
        else
        {
            return null;
        }

        if (Missing(result.Length, column) is { } missing) FrameSimd.Clear(result, missing);
        return FrameColumn.Bools("", result, null);
    }

    private static FrameColumn? AsDouble(FrameColumn column, bool[]? missing) => column.Type switch
    {
        FrameType.Int => FrameColumn.Doubles("", ToDoubles(column).ToArray(), missing),
        FrameType.Double => FrameColumn.Doubles("", Cells<double>(column).ToArray(), missing),
        _ => null
    };

    private static FrameColumn? AsInt(FrameColumn column, bool[]? missing)
    {
        if (column.Type == FrameType.Int) return FrameColumn.Ints("", Cells<long>(column).ToArray(), missing);
        if (column.Type != FrameType.Double) return null;

        const double twoToThe63 = 9223372036854775808.0;
        var cells = Cells<double>(column);
        var result = new long[cells.Length];
        for (var i = 0; i < result.Length; i++)
        {
            if (missing is not null && missing[i]) continue;
            // int gives a larger number for one that no long holds, and says what is wrong with NaN and infinity.
            if (!(cells[i] >= -twoToThe63 && cells[i] < twoToThe63)) return null;
            result[i] = (long)cells[i];
        }

        return FrameColumn.Ints("", result, missing);
    }

    // min keeps the value it holds unless the next is less than it, and max unless it is greater, so of two that are
    // equal, or where either is NaN, the first is kept.
    private static FrameColumn? Extremes(bool largest, FrameColumn[] args, int length, bool[]? missing)
    {
        var type = args[0].Type;
        foreach (var arg in args)
            if (arg.Type != type)
                return Mixed(largest, args, length, missing);

        switch (type)
        {
            case FrameType.Int:
                var ints = Spread(Cells<long>(args[0]), length);
                foreach (var arg in args.AsSpan(1)) FrameSimd.Choose(largest, ints, Cells<long>(arg), ints);
                return FrameColumn.Ints("", ints, missing);
            case FrameType.Double:
                var doubles = Spread(Cells<double>(args[0]), length);
                foreach (var arg in args.AsSpan(1)) FrameSimd.Choose(largest, doubles, Cells<double>(arg), doubles);
                return FrameColumn.Doubles("", doubles, missing);
            default:
                var decimals = Spread(Cells<decimal>(args[0]), length);
                foreach (var arg in args.AsSpan(1))
                {
                    var next = Cells<decimal>(arg);
                    for (var i = 0; i < length; i++)
                    {
                        var value = next[next.Length == length ? i : 0];
                        if (largest ? value > decimals[i] : value < decimals[i]) decimals[i] = value;
                    }
                }

                return FrameColumn.Decimals("", decimals, missing);
        }
    }

    private static T[] Spread<T>(ReadOnlySpan<T> cells, int length)
    {
        if (cells.Length == length) return cells.ToArray();
        var result = new T[length];
        Array.Fill(result, cells[0]);
        return result;
    }

    // Ints with doubles or decimals. Each row gives the value that was chosen, so the column is of ints where every
    // chosen one was an int, and otherwise of the other type.
    private static FrameColumn Mixed(bool largest, FrameColumn[] args, int length, bool[]? missing)
    {
        var chosen = new int[length];
        var ints = true;
        var sign = largest ? 1 : -1;
        for (var i = 0; i < length; i++)
        {
            if (missing is not null && missing[i]) continue;
            var held = 0;
            for (var next = 1; next < args.Length; next++)
                if (Order(args[next], args[held], i) * sign > 0)
                    held = next;
            chosen[i] = held;
            ints &= args[held].Type == FrameType.Int;
        }

        if (ints)
        {
            var result = new long[length];
            for (var i = 0; i < length; i++)
                if (missing is null || !missing[i])
                    result[i] = At<long>(args[chosen[i]], i);
            return FrameColumn.Ints("", result, missing);
        }

        if (args.Any(a => a.Type == FrameType.Decimal))
        {
            var result = new decimal[length];
            for (var i = 0; i < length; i++)
                if (missing is null || !missing[i])
                    result[i] = DecimalAt(args[chosen[i]], i);
            return FrameColumn.Decimals("", result, missing);
        }

        var doubles = new double[length];
        for (var i = 0; i < length; i++)
            if (missing is null || !missing[i])
                doubles[i] = args[chosen[i]].Type == FrameType.Int
                    ? At<long>(args[chosen[i]], i)
                    : At<double>(args[chosen[i]], i);
        return FrameColumn.Doubles("", doubles, missing);
    }

    // The cell of a row, where a column of one cell gives it to every row.
    private static T At<T>(FrameColumn column, int row) => Cells<T>(column)[column.Length == 1 ? 0 : row];

    private static decimal DecimalAt(FrameColumn column, int row) =>
        column.Type == FrameType.Int ? At<long>(column, row) : At<decimal>(column, row);

    // Above, below or neither, by exact value. NaN is neither.
    private static int Order(FrameColumn a, FrameColumn b, int row) => (a.Type, b.Type) switch
    {
        (FrameType.Int, FrameType.Int) => At<long>(a, row).CompareTo(At<long>(b, row)),
        (FrameType.Int, FrameType.Double) => Evaluator.CompareExactly(At<long>(a, row), At<double>(b, row)) ?? 0,
        (FrameType.Double, FrameType.Int) => -(Evaluator.CompareExactly(At<long>(b, row), At<double>(a, row)) ?? 0),
        (FrameType.Double, FrameType.Double) => At<double>(a, row) is var x && At<double>(b, row) is var y && x < y ? -1
            : At<double>(a, row) > At<double>(b, row) ? 1 : 0,
        _ => DecimalAt(a, row).CompareTo(DecimalAt(b, row))
    };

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

        if (Missing(length, a, b) is { } missing) FrameSimd.Clear(result, missing);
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

    // Where any is missing, or null where none ever is. A column of one cell marks every row or none.
    private static bool[]? Missing(int length, params ReadOnlySpan<FrameColumn> columns)
    {
        bool[]? result = null;
        foreach (var column in columns)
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
