using System.Numerics;

namespace Lispish;

/// <summary>The summaries that f/agg knows, by the names they are written with.</summary>
internal enum FrameSummaryKind { Count, Sum, Mean, Min, Max, Median, NDistinct, First, Last }

/// <summary>
/// One summary of one column in each group, worked out a batch of rows at a time: <see cref="Add"/> is given each batch
/// with the group of each of its rows, and <see cref="Finish"/> gives a value for each group. A group with nothing to
/// summarise counts 0 and sums to 0, and every other summary of it is missing. All but the median and n-distinct keep
/// only a fixed amount for each group.
/// </summary>
internal abstract class FrameSummariser
{
    public abstract void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count);

    public abstract FrameColumn Finish(int count);

    /// <summary>
    /// What summarises columns of the type that <paramref name="column"/> is, or null for the rows themselves.
    /// <paramref name="add"/>, <paramref name="toDouble"/> and <paramref name="compare"/> are Lispish's, for a column of
    /// any type.
    /// </summary>
    public static FrameSummariser For(FrameSummaryKind kind, FrameColumn? column, string what,
        Func<SExprBase, SExprBase, SExprBase> add, Func<SExprBase, double> toDouble, Comparison<SExprBase> compare)
    {
        if (column is null) return new RowCounter();
        switch (kind)
        {
            case FrameSummaryKind.Count: return new PresentCounter();
            case FrameSummaryKind.NDistinct: return column.NewDistinctCounter();
            case FrameSummaryKind.First or FrameSummaryKind.Last:
                return column.NewPicker(kind == FrameSummaryKind.Last);
            case FrameSummaryKind.Min or FrameSummaryKind.Max:
                return column.NewExtreme(kind == FrameSummaryKind.Max, compare);
        }

        var name = kind.ToString().ToLowerInvariant();
        if (column.Type is not (FrameType.Int or FrameType.Double or FrameType.Decimal or FrameType.Any))
            throw new EvalException(
                $"{name} needs numbers, but {what} is a {column.Type.ToString().ToLowerInvariant()} column", default);

        return (kind, column.Type) switch
        {
            (FrameSummaryKind.Median, FrameType.Decimal) => new DecimalMedian(),
            (FrameSummaryKind.Median, _) => new Median(toDouble),
            (_, FrameType.Int) => new IntSum(kind == FrameSummaryKind.Mean),
            (_, FrameType.Double) => new NumberSum<double>(kind == FrameSummaryKind.Mean, FrameColumn.Doubles),
            (_, FrameType.Decimal) => new NumberSum<decimal>(kind == FrameSummaryKind.Mean, FrameColumn.Decimals),
            _ => new AnySum(kind == FrameSummaryKind.Mean, add, toDouble)
        };
    }

    protected static void Grow<T>(ref T[] cells, int count)
    {
        if (cells.Length < count) Array.Resize(ref cells, Math.Max(count, cells.Length * 2));
    }

    private static FrameColumn Counts(long[] counts, int count)
    {
        Grow(ref counts, count);
        return FrameColumn.Ints("", counts[..count], null);
    }

    private sealed class RowCounter : FrameSummariser
    {
        private long[] _counts = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _counts, count);
            foreach (var group in groups) _counts[group]++;
        }

        public override FrameColumn Finish(int count) => Counts(_counts, count);
    }

    private sealed class PresentCounter : FrameSummariser
    {
        private long[] _counts = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _counts, count);
            for (var row = 0; row < groups.Length; row++)
                if (!column!.IsMissing(row)) _counts[groups[row]]++;
        }

        public override FrameColumn Finish(int count) => Counts(_counts, count);
    }

    // Longs are added in 128 bits, which no number of rows can overflow.
    private sealed class IntSum(bool mean) : FrameSummariser
    {
        private Int128[] _sums = [];
        private long[] _counts = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _sums, count);
            Grow(ref _counts, count);
            var typed = (FrameColumn.TypedColumn<long>)column!;
            var cells = typed.Cells;
            var missing = typed.Missing;
            for (var row = 0; row < groups.Length; row++)
            {
                if (!missing.IsEmpty && missing[row]) continue;
                _sums[groups[row]] += cells[row];
                _counts[groups[row]]++;
            }
        }

        public override FrameColumn Finish(int count)
        {
            Grow(ref _sums, count);
            Grow(ref _counts, count);
            if (mean)
                return FrameColumn.Doubles("",
                    [.. Enumerable.Range(0, count).Select(i => _counts[i] == 0 ? 0 : (double)_sums[i] / _counts[i])],
                    Empty(_counts, count));

            var sums = _sums.AsSpan(0, count);
            var fits = true;
            foreach (var sum in sums) fits &= sum >= long.MinValue && sum <= long.MaxValue;
            if (fits)
            {
                var result = new long[count];
                for (var i = 0; i < count; i++) result[i] = (long)sums[i];
                return FrameColumn.Ints("", result, null);
            }

            return FrameColumn.Of("", [.. _sums.Take(count).Select(sum => (SExprBase)Numbers.Integer((BigInteger)sum))]);
        }
    }

    private static bool[]? Empty(long[] counts, int count)
    {
        bool[]? missing = null;
        for (var i = 0; i < count; i++)
            if (counts[i] == 0) (missing ??= new bool[count])[i] = true;
        return missing;
    }

    private sealed class NumberSum<T>(bool mean, Func<string, T[], bool[]?, FrameColumn> make) : FrameSummariser
        where T : struct, INumber<T>
    {
        private T[] _sums = [];
        private long[] _counts = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _sums, count);
            Grow(ref _counts, count);
            var typed = (FrameColumn.TypedColumn<T>)column!;
            var cells = typed.Cells;
            var missing = typed.Missing;
            for (var row = 0; row < groups.Length; row++)
            {
                if (!missing.IsEmpty && missing[row]) continue;
                _sums[groups[row]] += cells[row];
                _counts[groups[row]]++;
            }
        }

        public override FrameColumn Finish(int count)
        {
            Grow(ref _sums, count);
            Grow(ref _counts, count);
            var result = _sums[..count];
            if (!mean) return make("", result, null);
            for (var i = 0; i < count; i++)
                if (_counts[i] > 0) result[i] /= T.CreateChecked(_counts[i]);
            return make("", result, Empty(_counts, count));
        }
    }

    private sealed class AnySum(bool mean, Func<SExprBase, SExprBase, SExprBase> add, Func<SExprBase, double> toDouble) : FrameSummariser
    {
        private SExprBase[] _sums = [];
        private double[] _totals = [];
        private long[] _counts = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _sums, count);
            Grow(ref _totals, count);
            Grow(ref _counts, count);
            for (var row = 0; row < groups.Length; row++)
            {
                if (column!.IsMissing(row)) continue;
                var (group, value) = (groups[row], column[row]);
                var number = toDouble(value); // which also says whether it is a number at all
                if (mean) _totals[group] += number;
                else _sums[group] = _counts[group] == 0 ? value : add(_sums[group], value);
                _counts[group]++;
            }
        }

        public override FrameColumn Finish(int count)
        {
            Grow(ref _sums, count);
            Grow(ref _totals, count);
            Grow(ref _counts, count);
            return FrameColumn.Of("", [.. Enumerable.Range(0, count).Select(i => (SExprBase)(mean
                ? _counts[i] == 0 ? NilValue.Instance : new DoubleValue(_totals[i] / _counts[i])
                : _counts[i] == 0 ? new IntValue(0) : _sums[i]))]);
        }
    }

    // A median needs every value, so these keep them.
    private sealed class Median(Func<SExprBase, double> toDouble) : FrameSummariser
    {
        private List<double>?[] _values = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _values, count);
            var ints = column as FrameColumn.TypedColumn<long>;
            var doubles = column as FrameColumn.TypedColumn<double>;
            for (var row = 0; row < groups.Length; row++)
            {
                if (column!.IsMissing(row)) continue;
                (_values[groups[row]] ??= []).Add(ints is not null ? ints.Cells[row]
                    : doubles is not null ? doubles.Cells[row]
                    : toDouble(column[row]));
            }
        }

        public override FrameColumn Finish(int count)
        {
            Grow(ref _values, count);
            var result = new double[count];
            bool[]? missing = null;
            for (var group = 0; group < count; group++)
            {
                if (_values[group] is not { } values)
                {
                    (missing ??= new bool[count])[group] = true;
                    continue;
                }

                // NaN sorts first, and makes the median NaN.
                values.Sort();
                var middle = values.Count / 2;
                result[group] = double.IsNaN(values[0]) ? double.NaN
                    : values.Count % 2 == 1 ? values[middle]
                    : values[middle - 1] / 2 + values[middle] / 2;
            }

            return FrameColumn.Doubles("", result, missing);
        }
    }

    private sealed class DecimalMedian : FrameSummariser
    {
        private List<decimal>?[] _values = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _values, count);
            var typed = (FrameColumn.TypedColumn<decimal>)column!;
            for (var row = 0; row < groups.Length; row++)
                if (!typed.IsMissing(row)) (_values[groups[row]] ??= []).Add(typed.Cells[row]);
        }

        public override FrameColumn Finish(int count)
        {
            Grow(ref _values, count);
            var result = new decimal[count];
            bool[]? missing = null;
            for (var group = 0; group < count; group++)
            {
                if (_values[group] is not { } values)
                {
                    (missing ??= new bool[count])[group] = true;
                    continue;
                }

                values.Sort();
                var middle = values.Count / 2;
                result[group] = values.Count % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
            }

            return FrameColumn.Decimals("", result, missing);
        }
    }

    internal sealed class Distinct<T> : FrameSummariser
    {
        private readonly HashSet<(int, T)> _seen = [];
        private long[] _counts = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _counts, count);
            var typed = (FrameColumn.TypedColumn<T>)column!;
            var cells = typed.Cells;
            for (var row = 0; row < groups.Length; row++)
                if (!typed.IsMissing(row) && _seen.Add((groups[row], cells[row]))) _counts[groups[row]]++;
        }

        public override FrameColumn Finish(int count) => Counts(_counts, count);
    }

    internal sealed class AnyDistinct : FrameSummariser
    {
        private readonly HashSet<(int, SExprBase)> _seen = [];
        private long[] _counts = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _counts, count);
            for (var row = 0; row < groups.Length; row++)
                if (!column!.IsMissing(row) && _seen.Add((groups[row], column[row]))) _counts[groups[row]]++;
        }

        public override FrameColumn Finish(int count) => Counts(_counts, count);
    }

    /// <summary>
    /// Keeps one value of each group: the one that <paramref name="replaces"/> says should take the place of what is held,
    /// given the new value and then the held one.
    /// </summary>
    internal sealed class Keep<T>(FrameColumn.TypedColumn<T> like, Func<T, T, bool> replaces) : FrameSummariser
    {
        private T[] _values = [];
        private bool[] _held = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _values, count);
            Grow(ref _held, count);
            var typed = (FrameColumn.TypedColumn<T>)column!;
            var cells = typed.Cells;
            var missing = typed.Missing;
            for (var row = 0; row < groups.Length; row++)
            {
                if (!missing.IsEmpty && missing[row]) continue;
                var group = groups[row];
                if (_held[group] && !replaces(cells[row], _values[group])) continue;
                _values[group] = cells[row];
                _held[group] = true;
            }
        }

        public override FrameColumn Finish(int count)
        {
            Grow(ref _values, count);
            Grow(ref _held, count);
            bool[]? missing = null;
            for (var i = 0; i < count; i++)
                if (!_held[i]) (missing ??= new bool[count])[i] = true;
            return like.With(_values[..count], missing);
        }
    }

    internal sealed class KeepAny(Func<SExprBase, SExprBase, bool> replaces) : FrameSummariser
    {
        private SExprBase?[] _values = [];

        public override void Add(FrameColumn? column, ReadOnlySpan<int> groups, int count)
        {
            Grow(ref _values, count);
            for (var row = 0; row < groups.Length; row++)
            {
                if (column!.IsMissing(row)) continue;
                var value = column[row];
                if (_values[groups[row]] is not { } held || replaces(value, held)) _values[groups[row]] = value;
            }
        }

        public override FrameColumn Finish(int count)
        {
            Grow(ref _values, count);
            return FrameColumn.Of("", [.. _values.Take(count).Select(v => v ?? NilValue.Instance)]);
        }
    }
}
