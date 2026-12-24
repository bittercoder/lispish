using System.Collections.Immutable;

namespace Lispish;

// The verbs that give a frame with other rows or columns. Each is called from lib/frames.lsp.
public sealed partial class Evaluator
{
    private const int DefaultRows = 10;

    private void DefineFrameVerbs()
    {
        void Define(string name, string signature, string doc, Func<IReadOnlyList<SExprBase>, SExprBase> body) =>
            DefineBuiltin(name, body, signature: signature, doc: doc);

        Define("%frame-where", "frame expression", "The rows of a frame where an expression is true.",
            args => Where(AsFrame("f/where", args[0]), args[1]));
        Define("%frame-with", "frame & names-and-expressions", "A frame with columns made by expressions.",
            args => With(AsFrame("f/with", args[0]), args));
        Define("%frame-sort", "frame & keys", "A frame with its rows in the order of expressions.",
            args => Sorted(AsFrame("f/sort-by", args[0]), [.. args.Skip(1)]));
        Define("%frame-select", "frame names", "A frame of some of a frame's columns.", args =>
        {
            var frame = AsFrame("f/select", args[0]);
            return Of(frame, "f/select", [.. Names("f/select", args[1]).Select(n => Column("f/select", frame, n))]);
        });
        Define("%frame-drop", "frame names", "A frame without some of a frame's columns.", args =>
        {
            var frame = AsFrame("f/drop", args[0]);
            var dropped = Names("f/drop", args[1]).Select(n => Column("f/drop", frame, n)).ToHashSet();
            return Of(frame, "f/drop", [.. frame.Columns.Where(c => !dropped.Contains(c))]);
        });
        Define("%frame-rename", "frame names", "A frame with some columns renamed.",
            args => Renamed(AsFrame("f/rename", args[0]), args[1]));
        Define("%frame-head", "frame count", "The first rows of a frame.", args =>
        {
            var frame = AsFrame("f/head", args[0]);
            return frame.Head(RowCount("f/head", args[1]));
        });
        Define("%frame-tail", "frame count", "The last rows of a frame.", args =>
        {
            var frame = AsFrame("f/tail", args[0]);
            var count = Math.Min(RowCount("f/tail", args[1]), frame.Height);
            return new FrameValue([.. frame.Columns.Select(c => c.Slice(frame.Height - count, count))], count);
        });
        Define("%frame-distinct", "frame names", "A frame without the rows that repeat an earlier one.",
            args => Distinct(AsFrame("f/distinct", args[0]), args[1]));
        Define("%frame-drop-missing", "frame names", "A frame without the rows that have a missing value.", args =>
        {
            var frame = AsFrame("f/drop-missing", args[0]);
            var columns = NamedOrAll("f/drop-missing", frame, args[1]);
            return Pick(frame, Enumerable.Range(0, frame.Height).Where(row => !columns.Any(c => c.IsMissing(row))));
        });
        Define("%frame-fill-missing", "frame names-and-values", "A frame with missing values filled in.",
            args => Filled(AsFrame("f/fill-missing", args[0]), args[1]));
    }

    private static int RowCount(string verb, SExprBase value) => value is IntValue { Value: >= 0 } count
        ? (int)Math.Min(count.Value, int.MaxValue)
        : throw new EvalException($"{verb}: the number of rows is a whole number, 0 or more, got {value.ToSyntax()}", default);

    private static string ColumnList(FrameValue frame) => string.Join(" ", frame.Columns.Select(c => ":" + c.Name));

    private static System.Collections.Generic.List<SExprBase> Names(string verb, SExprBase names) =>
        ItemsOf(names, () => $"{verb}: expected column names, got {names.ToSyntax()}");

    private static System.Collections.Generic.List<FrameColumn> NamedOrAll(string verb, FrameValue frame, SExprBase names)
    {
        var wanted = Names(verb, names);
        return wanted.Count == 0 ? [.. frame.Columns] : [.. wanted.Select(n => Column(verb, frame, n))];
    }

    // A frame of the columns, with the rows of the one they came from.
    private static FrameValue Of(FrameValue frame, string verb, ImmutableArray<FrameColumn> columns)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in columns) RequireNewName(verb, names, column.Name);
        return new FrameValue(columns, frame.Height);
    }

    // Some of the rows of a frame, which is the frame itself where that is all of them in order.
    private static FrameValue Pick(FrameValue frame, IEnumerable<int> wanted)
    {
        var rows = wanted.ToArray();
        if (rows.Length == frame.Height && rows.Select((row, i) => row == i).All(same => same)) return frame;
        var columns = ImmutableArray.CreateBuilder<FrameColumn>(frame.Width);
        foreach (var column in frame.Columns) columns.Add(column.Take(rows));
        return new FrameValue(columns.MoveToImmutable(), rows.Length);
    }

    private FrameValue Where(FrameValue frame, SExprBase expression)
    {
        var (kept, _) = Split(ValuesOf("f/where", frame, expression));
        return Pick(frame, kept);
    }

    // Each column is made from the frame as it is by then, so a later one can use an earlier one.
    private FrameValue With(FrameValue frame, IReadOnlyList<SExprBase> args)
    {
        for (var i = 1; i + 1 < args.Count; i += 2)
        {
            var name = ColumnName("f/with", args[i]);
            var made = ValuesOf("f/with", frame, args[i + 1]).Named(name);
            var at = 0;
            while (at < frame.Width && frame.Columns[at].Name != name) at++;
            var columns = at < frame.Width ? frame.Columns.SetItem(at, made) : frame.Columns.Add(made);
            frame = new FrameValue(columns, frame.Height);
        }

        return frame;
    }

    private static FrameValue Renamed(FrameValue frame, SExprBase written)
    {
        var names = Names("f/rename", written);
        if (names.Count % 2 != 0) throw new EvalException("f/rename takes old and new names in pairs", default);

        var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < names.Count; i += 2)
            renamed[Column("f/rename", frame, names[i]).Name] = ColumnName("f/rename", names[i + 1]);
        return Of(frame, "f/rename",
            [.. frame.Columns.Select(c => renamed.TryGetValue(c.Name, out var other) ? c.Named(other) : c)]);
    }

    private static FrameValue Distinct(FrameValue frame, SExprBase names)
    {
        var columns = NamedOrAll("f/distinct", frame, names);
        var seen = new HashSet<int>(new SameRows(columns));
        return Pick(frame, Enumerable.Range(0, frame.Height).Where(seen.Add));
    }

    private sealed class SameRows(System.Collections.Generic.List<FrameColumn> columns) : IEqualityComparer<int>
    {
        public bool Equals(int x, int y)
        {
            foreach (var column in columns)
                if (!column.SameCell(x, y)) return false;
            return true;
        }

        public int GetHashCode(int row)
        {
            var hash = new HashCode();
            foreach (var column in columns) hash.Add(column.CellHash(row));
            return hash.ToHashCode();
        }
    }

    private static FrameValue Filled(FrameValue frame, SExprBase written)
    {
        var pairs = ItemsOf(written, () => "f/fill-missing takes column names and values in pairs");
        if (pairs.Count == 0 || pairs.Count % 2 != 0)
            throw new EvalException("f/fill-missing takes column names and values in pairs", default);

        var columns = frame.Columns;
        for (var i = 0; i < pairs.Count; i += 2)
        {
            var column = Column("f/fill-missing", frame, pairs[i]);
            var at = 0;
            while (columns[at].Name != column.Name) at++;
            column = columns[at];
            var values = new SExprBase[column.Length];
            var changed = false;
            for (var row = 0; row < values.Length; row++)
            {
                changed |= column.IsMissing(row);
                values[row] = column.IsMissing(row) ? pairs[i + 1] : column[row];
            }

            if (changed) columns = columns.SetItem(at, FrameColumn.Of(column.Name, values));
        }

        return new FrameValue(columns, frame.Height);
    }

    // ---- sorting

    // Rows that tie on every key stay as they were. A missing value goes last, and NaN just before it, whichever way
    // round a key is.
    private FrameValue Sorted(FrameValue frame, ImmutableArray<SExprBase> keys)
    {
        var orders = keys.Select(key =>
        {
            var descending = key is DescendingExpression;
            var values = ValuesOf("f/sort-by", frame,
                key is DescendingExpression { Key: var inner } ? inner : key);
            return Order(values, descending ? -1 : 1);
        }).ToArray();

        var rows = Enumerable.Range(0, frame.Height).ToArray();
        try
        {
            Array.Sort(rows, (x, y) =>
            {
                foreach (var order in orders)
                    if (order(x, y) is var result and not 0) return result;
                return x.CompareTo(y);
            });
        }
        catch (InvalidOperationException e) when (e.InnerException is EvalException inner)
        {
            throw inner;
        }

        return Pick(frame, rows);
    }

    private static Comparison<int> Order(FrameColumn column, int direction) => column switch
    {
        FrameColumn.TypedColumn<long> ints => Order(column, direction, x => ints.Cells[x]),
        FrameColumn.TypedColumn<decimal> decimals => Order(column, direction, x => decimals.Cells[x]),
        FrameColumn.TypedColumn<DateTime> dates => Order(column, direction, x => dates.Cells[x]),
        FrameColumn.TypedColumn<bool> bools => Order(column, direction, x => bools.Cells[x]),
        FrameColumn.TypedColumn<double> doubles => Ranked(column, direction,
            x => double.IsNaN(doubles.Cells[x]), (x, y) => doubles.Cells[x].CompareTo(doubles.Cells[y])),
        FrameColumn.TypedColumn<string> strings => Ranked(column, direction, _ => false,
            (x, y) => StringComparer.InvariantCulture.Compare(strings.Cells[x], strings.Cells[y])),
        _ => Ranked(column, direction, x => IsNotANumber(column[x]), (x, y) => CompareValues(column[x], column[y]))
    };

    private static Comparison<int> Order<T>(FrameColumn column, int direction, Func<int, T> cell) where T : IComparable<T> =>
        Ranked(column, direction, _ => false, (x, y) => cell(x).CompareTo(cell(y)));

    private static Comparison<int> Ranked(FrameColumn column, int direction, Func<int, bool> notANumber,
        Func<int, int, int> compare) => (x, y) =>
    {
        var (first, second) = (Rank(x), Rank(y));
        return first != second ? first - second : first == 0 ? direction * Math.Sign(compare(x, y)) : 0;

        int Rank(int row) => column.IsMissing(row) ? 2 : notANumber(row) ? 1 : 0;
    };

    internal static bool IsNotANumber(SExprBase value) =>
        value is DoubleValue { Value: double.NaN } or FloatValue { Value: float.NaN };

    // For a column of any type, in the order that sort would put them.
    private static int CompareValues(SExprBase a, SExprBase b) => (a, b) switch
    {
        (StringValue x, StringValue y) => StringComparer.InvariantCulture.Compare(x.Value, y.Value),
        _ => Order(a, b, "f/sort-by") ?? 0
    };
}
