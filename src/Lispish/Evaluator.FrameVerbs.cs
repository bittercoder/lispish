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
            var names = Names("f/select", args[1]);
            var columns = names.Select((n, i) => Column("f/select", frame, n, 1 + i)).ToImmutableArray();
            var seen = new Dictionary<string, Spot>(StringComparer.Ordinal);
            for (var i = 0; i < columns.Length; i++)
                RequireNewName("f/select", seen, columns[i].Name, Spot.Arg(1 + i), $"Name :{columns[i].Name} once.");
            return new FrameValue(columns, frame.Height);
        });
        Define("%frame-drop", "frame names", "A frame without some of a frame's columns.", args =>
        {
            var frame = AsFrame("f/drop", args[0]);
            var dropped = Names("f/drop", args[1]).Select((n, i) => Column("f/drop", frame, n, 1 + i)).ToHashSet();
            return new FrameValue([.. frame.Columns.Where(c => !dropped.Contains(c))], frame.Height);
        });
        Define("%frame-rename", "frame names", "A frame with some columns renamed.",
            args => Renamed(AsFrame("f/rename", args[0]), args[1]));
        Define("%frame-head", "frame counts", "The first rows of a frame.", args =>
        {
            var frame = AsFrame("f/head", args[0]);
            return frame.Head(RowCount("f/head", args[1]));
        });
        Define("%frame-tail", "frame counts", "The last rows of a frame.", args =>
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

    // The number of rows that f/head or f/tail was asked for, from what was given after the frame.
    private static int RowCount(string verb, SExprBase given)
    {
        var counts = Names(verb, given);
        if (counts.Count > 1)
            throw About($"{verb} takes a frame and one number of rows, but was given {counts.Count}", Spot.Arg(2),
                "Wrong number of arguments", "this is one too many", $"Give one number, such as ({verb} df 5).");
        return counts is not [var value] ? DefaultRows
            : value is IntValue { Value: >= 0 } count ? (int)Math.Min(count.Value, int.MaxValue)
            : throw About($"{verb}: the number of rows is a whole number, 0 or more, but was given {Blame.Shown(value)}",
                Spot.Arg(1), "Bad number of rows",
                value is IntValue ? "this is less than 0" : $"this is {Blame.Describe(value)}",
                $"Give 0 or more, or leave it out for {DefaultRows} rows.");
    }

    private static string ColumnList(FrameValue frame) => string.Join(" ", frame.Columns.Select(c => ":" + c.Name));

    private static System.Collections.Generic.List<SExprBase> Names(string verb, SExprBase names) =>
        ItemsOf(names, () => $"{verb}: expected column names, got {names.ToSyntax()}");

    private static System.Collections.Generic.List<FrameColumn> NamedOrAll(string verb, FrameValue frame, SExprBase names)
    {
        var wanted = Names(verb, names);
        return wanted.Count == 0 ? [.. frame.Columns] : [.. wanted.Select((n, i) => Column(verb, frame, n, 1 + i))];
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
            var name = ColumnName("f/with", args[i], Spot.Arg(i));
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
        const string function = "f/rename";
        var names = Names(function, written);
        if (names.Count % 2 != 0)
        {
            var old = Column(function, frame, names[^1], names.Count).Name;
            throw About($"{function} takes old and new names in pairs, but :{old} has no new name", Spot.Arg(names.Count),
                "Name without a new name", $"no new name follows :{old}",
                $"Put the new name after it, such as :{old} :new-name.");
        }

        var renamed = new Dictionary<string, (string Name, int Argument)>(StringComparer.Ordinal);
        for (var i = 0; i < names.Count; i += 2)
        {
            var old = Column(function, frame, names[i], 1 + i).Name;
            var name = ColumnName(function, names[i + 1], Spot.Arg(2 + i));
            if (!renamed.TryAdd(old, (name, 2 + i)))
                throw EvalException.About($"{function}: :{old} is renamed twice",
                    new CallFault(Spot.Arg(1 + i), "Column renamed twice", $":{old} is here again")
                    {
                        Also = [(Spot.Arg(renamed[old].Argument - 1), "it was renamed here")],
                        Hint = $"Give :{old} one new name."
                    });
        }

        var columns = frame.Columns.Select(c => renamed.TryGetValue(c.Name, out var other) ? c.Named(other.Name) : c)
            .ToImmutableArray();
        var taken = new HashSet<string>(frame.Columns.Where(c => !renamed.ContainsKey(c.Name)).Select(c => c.Name),
            StringComparer.Ordinal);
        foreach (var (old, (name, argument)) in renamed.OrderBy(r => r.Value.Argument))
            if (!taken.Add(name))
                throw About($"{function}: two columns would be named :{name}", Spot.Arg(argument),
                    "Two columns of one name", $"there would be two :{name} columns",
                    $"Choose another name, or rename :{name} in the same call.");
        return new FrameValue(columns, frame.Height);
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
        const string function = "f/fill-missing";
        var pairs = ItemsOf(written, () => $"{function} takes column names and values in pairs");
        if (pairs.Count == 0)
            throw About($"{function} takes column names and values in pairs, but was given none", Spot.Call,
                "Nothing to fill", "no columns to fill", "Name a column and a value, such as :units 0.");

        var columns = frame.Columns;
        var filled = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < pairs.Count; i += 2)
        {
            var column = Column(function, frame, pairs[i], 1 + i);
            if (i + 1 == pairs.Count)
                throw About($"{function} takes column names and values in pairs, but :{column.Name} has no value",
                    Spot.Arg(1 + i), "Name without a value", $"no value follows :{column.Name}",
                    $"Put the value after it, such as :{column.Name} 0.");
            if (!filled.TryAdd(column.Name, 1 + i))
                throw EvalException.About($"{function}: :{column.Name} is given twice",
                    new CallFault(Spot.Arg(1 + i), "Column given twice", $":{column.Name} is here again")
                    {
                        Also = [(Spot.Arg(filled[column.Name]), "it was given here")],
                        Hint = $"Give one value for :{column.Name}."
                    });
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
            var expression = (FrameExpression)(key is DescendingExpression { Key: var inner } ? inner : key);
            var order = Order(ValuesOf("f/sort-by", frame, expression), key is DescendingExpression ? -1 : 1);
            return (Comparison<int>)((x, y) =>
            {
                try
                {
                    return order(x, y);
                }
                catch (EvalException e) when (!e.Position.IsKnown)
                {
                    throw Wrong($"f/sort-by cannot put these values in order: {e.Detail.Replace("f/sort-by: ", "")}", PositionOf(expression),
                        "Values that cannot be compared", "not all of these can be compared",
                        "Sort by a column of one type, or make the values one type first with f/with.", e.InnerException);
                }
            });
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
