using System.Collections.Immutable;

namespace Lispish;

// f/describe, f/append, f/join and the pivots. Each is called from lib/frames.lsp by a function of the same arguments,
// so that an argument's place here says which one of the program's to underline (see EvalException.ForArgument).
public sealed partial class Evaluator
{
    private void DefineFrameCombining()
    {
        DefineBuiltin("%frame-describe", args => Described(FrameArgument("f/describe", args[0], 0)),
            signature: "frame", doc: "A frame that describes the columns of a frame.");
        DefineBuiltin("%frame-append", args => Appended(Names("f/append", args[0])),
            signature: "frames", doc: "The rows of frames, one after another.");
        DefineBuiltin("%frame-join", args => Joined(args[0], args[1], args[2]),
            signature: "left right options", doc: "Two frames matched on key columns.");
        DefineBuiltin("%frame-pivot-longer", args => PivotedLonger(args[0], args[1], args[2]),
            signature: "frame columns options", doc: "A frame with columns turned into rows.");
        DefineBuiltin("%frame-pivot-wider", args => PivotedWider(args[0], args[1]),
            signature: "frame options", doc: "A frame with rows turned into columns.");
    }

    // An error about the argument at a place, or about the whole call where the place is -1.
    private static EvalException Argument(
        int argument, string message, string title, string label, string? hint = null) =>
        EvalException.ForArgument(argument, message, Says(title, label, hint));

    private static FrameValue FrameArgument(string function, SExprBase value, int argument) => value switch
    {
        FrameValue frame => frame,
        GroupedFrameValue => throw Argument(argument, $"{function}: expected a frame, but was given a grouped frame",
            "Grouped frame", "this is a grouped frame", GroupedHint),
        _ => throw Argument(argument, $"{function}: expected a frame, but was given {Blame.Shown(value)}",
            "Expected a frame", $"this is {Blame.Describe(value)}")
    };

    // The options that follow a function's other arguments, each with the place of its value among the arguments.
    private static Dictionary<string, (SExprBase Value, int Argument)> Options(
        string function, SExprBase written, int first, params string[] known)
    {
        var items = ItemsOf(written, () => $"{function}: options come in pairs of a name and a value");
        var options = new Dictionary<string, (SExprBase, int)>(StringComparer.Ordinal);
        for (var i = 0; i < items.Count; i += 2)
        {
            var list = string.Join(" ", known.Select(k => ":" + k));
            if (items[i] is not KeywordValue keyword || !known.Contains(keyword.Name))
                throw Argument(first + i, $"{function}: there is no option {items[i].ToSyntax()}; the options are {list}",
                    "Unknown option", $"{function} has no {items[i].ToSyntax()} option",
                    (items[i] is KeywordValue near ? NearName(near.Name, known) : null) ?? $"Its options are {list}.");
            if (i + 1 == items.Count)
                throw Argument(first + i, $"{function}: the option :{keyword.Name} has no value",
                    "Option without a value", "no value follows this", $"Put a value after :{keyword.Name}.");
            if (!options.TryAdd(keyword.Name, (items[i + 1], first + i + 1)))
                throw Argument(first + i, $"{function}: the option :{keyword.Name} is given twice",
                    "Option given twice", "this was already given", $"Keep one :{keyword.Name}.");
        }

        return options;
    }

    // A column name, or an error about what was given for one.
    private static string NameArgument(string function, SExprBase name, int argument) => name switch
    {
        KeywordValue keyword => keyword.Name,
        StringValue text => text.Value,
        _ => throw Argument(argument, $"{function}: a column name is a keyword or a string, but was given {Blame.Shown(name)}",
            "Expected a column name", $"this is {Blame.Describe(name)}", "Name a column, as :units.")
    };

    // The column of a name that was given as an argument.
    private static FrameColumn ColumnArgument(string function, FrameValue frame, SExprBase name, int argument, string? side = null)
    {
        var wanted = NameArgument(function, name, argument);
        var names = frame.Columns.Select(c => c.Name);
        return frame.Column(wanted) ?? throw Argument(argument,
            side is null
                ? $"{function}: there is no column :{wanted}; the columns are {ColumnList(frame)}"
                : $"{function}: the {side} frame has no column :{wanted}; its columns are {ColumnList(frame)}",
            "Unknown column", $"the {(side is null ? "" : side + " ")}frame has no :{wanted} column",
            NearName(wanted, names) ?? $"The columns are {ColumnList(frame)}.");
    }

    // ---- describe

    private FrameValue Described(FrameValue frame)
    {
        var columns = frame.Columns;
        var whole = new int[frame.Height];

        FrameColumn Summary(FrameSummaryKind kind, FrameColumn column)
        {
            var summariser = FrameSummariser.For(kind, column, ":" + column.Name, Add, ToDouble, (a, b) => CompareValues(a, b));
            summariser.Add(column, whole, 1);
            return summariser.Finish(1);
        }

        var names = columns.Select(c => c.Name).ToList();
        var numeric = columns.Select(c => c.Type is FrameType.Int or FrameType.Double or FrameType.Decimal).ToList();
        var ordered = columns.Select((c, i) => numeric[i] || c.Type is FrameType.String or FrameType.Date).ToList();
        SExprBase[] Each(Func<FrameColumn, int, SExprBase> value) => [.. columns.Select(value)];
        SExprBase Of(FrameSummaryKind kind, FrameColumn column, bool applies) =>
            applies ? Summary(kind, column)[0] : NilValue.Instance;

        var present = columns.Select(c => Enumerable.Range(0, c.Length).Count(row => !c.IsMissing(row))).ToList();
        return new FrameValue([
            FrameColumn.Of("column", [.. names.Select(n => (SExprBase)new KeywordValue(n))]),
            FrameColumn.Of("type", [.. columns.Select(c => (SExprBase)new KeywordValue(TypeName(c.Type)))]),
            FrameColumn.Ints("count", [.. present.Select(n => (long)n)], null),
            FrameColumn.Ints("missing", [.. present.Select(n => (long)(frame.Height - n))], null),
            FrameColumn.Of("distinct", Each((c, _) => Summary(FrameSummaryKind.NDistinct, c)[0])),
            FrameColumn.Of("mean", Each((c, i) => Of(FrameSummaryKind.Mean, c, numeric[i]))),
            FrameColumn.Any("min", Each((c, i) => Of(FrameSummaryKind.Min, c, ordered[i]))),
            FrameColumn.Of("median", Each((c, i) => Of(FrameSummaryKind.Median, c, numeric[i]))),
            FrameColumn.Any("max", Each((c, i) => Of(FrameSummaryKind.Max, c, ordered[i])))
        ], columns.Length);
    }

    // ---- append

    private static FrameValue Appended(System.Collections.Generic.List<SExprBase> values)
    {
        var frames = values.Select((v, i) => FrameArgument("f/append", v, i)).ToArray();
        if (frames.Length == 1) return frames[0];

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var names = frames.SelectMany(f => f.Columns).Select(c => c.Name).Where(seen.Add).ToList();
        var height = frames.Sum(f => f.Height);
        return new FrameValue(
            [.. names.Select(name => FrameJoining.Concat(name, [.. frames.Select(f => (f.Column(name), f.Height))]))], height);
    }

    // ---- join

    private static FrameValue Joined(SExprBase first, SExprBase second, SExprBase written)
    {
        const string function = "f/join";
        var left = FrameArgument(function, first, 0);
        var right = FrameArgument(function, second, 1);
        var options = Options(function, written, 2, "on", "how", "suffix");

        var how = "inner";
        string[] kinds = ["inner", "left", "right", "full", "semi", "anti"];
        if (options.TryGetValue("how", out var kind))
        {
            var meant = kind.Value switch
            {
                KeywordValue keyword => keyword.Name,
                StringValue spelled => spelled.Value,
                _ => ""
            };
            how = kind.Value is KeywordValue && kinds.Contains(meant)
                ? meant
                : throw Argument(kind.Argument,
                    $"{function}: :how is :inner, :left, :right, :full, :semi or :anti, but was given {Blame.Shown(kind.Value)}",
                    "Unknown kind of join", "this is not a kind of join",
                    (kinds.Contains(meant) ? $"Did you mean :{meant}?" : NearName(meant, kinds))
                    ?? ":how is :inner, :left, :right, :full, :semi or :anti.");
        }

        var suffix = "-right";
        if (options.TryGetValue("suffix", out var ending))
            suffix = ending.Value is StringValue { Value: { Length: > 0 } text }
                ? text
                : throw Argument(ending.Argument,
                    $"{function}: :suffix is a string that is not empty, but was given {Blame.Shown(ending.Value)}",
                    "Type mismatch", $"this is {Blame.Describe(ending.Value)}", "Give a string, as :suffix \"-other\".");

        if (!options.TryGetValue("on", out var on))
        {
            var shared = left.Columns.Select(c => c.Name).Where(n => right.Column(n) is not null).ToList();
            throw Argument(-1, $"{function} needs :on, the columns to match, such as :on :id", "Missing option",
                "no :on option",
                $"Add the column to match, such as :on :{(shared.Count > 0 ? shared[0] : "id")}.");
        }

        var pairs = on.Value switch
        {
            KeywordValue or StringValue => [(on.Value, on.Value)],
            MapValue map => [.. map.Items.Select(e => (e.Key, e.Value))],
            VectorValue vector => vector.Items.Select(n => (n, n)).ToList(),
            _ => throw Argument(on.Argument,
                $"{function}: :on is a column name, a vector of them, or a map from the left frame's names to the right's",
                "Expected a column name", $"this is {Blame.Describe(on.Value)}",
                "Write :on :id, :on #(:id :day) or :on {:customer :id}.")
        };
        if (pairs.Count == 0)
            throw Argument(on.Argument, $"{function}: :on names no columns", "Missing columns", "this is empty",
                "Name a column to match, as :on :id.");

        var keys = pairs.Select(p => (
            Left: ColumnArgument(function, left, p.Item1, on.Argument, "left"),
            Right: ColumnArgument(function, right, p.Item2, on.Argument, "right"))).ToList();
        var matchable = keys.Select(k => FrameJoining.Matchable(k.Left, k.Right) ?? throw Argument(on.Argument,
            $"{function} cannot match :{k.Left.Name}, {Article(k.Left.Type)} column, with :{k.Right.Name}, "
            + $"{Article(k.Right.Type)} column", "Type mismatch",
            $"{Article(k.Left.Type)} column and {Article(k.Right.Type)} column",
            k.Left.Type == FrameType.String || k.Right.Type == FrameType.String
                ? $"Make both strings first with f/with, as (f/with df :{(k.Left.Type == FrameType.String ? k.Right : k.Left).Name} "
                    + $"(str :{(k.Left.Type == FrameType.String ? k.Right : k.Left).Name}))."
                : "Make the two columns one type first with f/with.")).ToList();

        var (leftRows, rightRows) = Matches(
            [.. matchable.Select(k => k.Left)], left.Height, [.. matchable.Select(k => k.Right)], right.Height, how);

        if (how is "semi" or "anti")
            return Pick(left, leftRows);

        var rightKeys = keys.Select(k => k.Right.Name).ToHashSet(StringComparer.Ordinal);
        var names = new HashSet<string>(left.Columns.Select(c => c.Name), StringComparer.Ordinal);
        var columns = ImmutableArray.CreateBuilder<FrameColumn>();
        var lefts = leftRows.ToArray();
        var rights = rightRows.ToArray();
        var unmatchedRight = lefts.Contains(-1);
        foreach (var column in left.Columns)
        {
            var key = unmatchedRight ? keys.FirstOrDefault(k => k.Left == column) : default;
            columns.Add(key.Right is null ? column.Take(lefts) : Coalesced(column, lefts, key.Right, rights));
        }

        foreach (var column in right.Columns)
        {
            if (rightKeys.Contains(column.Name)) continue;
            var name = column.Name;
            if (names.Contains(name)) name += suffix;
            if (!names.Add(name))
                throw Argument(1, $"{function}: two columns would be named :{name}", "Two columns of one name",
                    $"its column would be named :{name}", "Give another :suffix, or rename a column with f/rename.");
            columns.Add(column.Take(rights).Named(name));
        }

        return new FrameValue(columns.ToImmutable(), lefts.Length);
    }

    private static string Article(FrameType type) =>
        type is FrameType.Int or FrameType.Any ? $"an {TypeName(type)}" : $"a {TypeName(type)}";

    // A key of the left frame, with the right's where there is no left row.
    private static FrameColumn Coalesced(FrameColumn left, int[] leftRows, FrameColumn right, int[] rightRows)
    {
        var rows = new int[leftRows.Length];
        for (var i = 0; i < rows.Length; i++) rows[i] = leftRows[i] >= 0 ? leftRows[i] : left.Length + rightRows[i];
        return FrameJoining.Concat(left.Name, [(left, left.Length), (right, right.Length)]).Take(rows);
    }

    // The rows of each side that make each row of the result, where -1 is none. Rows of the two sides are numbered by
    // their keys together, so that equal keys have equal numbers.
    private static (System.Collections.Generic.List<int> Left, System.Collections.Generic.List<int> Right) Matches(
        FrameColumn[] leftKeys, int leftHeight, FrameColumn[] rightKeys, int rightHeight, string how)
    {
        var grouper = new FrameGrouper(leftKeys.Length);
        var leftIds = grouper.Add(leftKeys, leftHeight);
        var rightIds = grouper.Add(rightKeys, rightHeight);

        static bool AnyMissing(FrameColumn[] keys, int row)
        {
            foreach (var key in keys)
                if (key.IsMissing(row)) return true;
            return false;
        }

        // The rows of one side with each number, as a chain: the first, then the next of each.
        static (int[] First, int[] Next) Chain(int[] ids, FrameColumn[] keys, int count)
        {
            var first = new int[count];
            Array.Fill(first, -1);
            var next = new int[ids.Length];
            for (var row = ids.Length - 1; row >= 0; row--)
            {
                if (AnyMissing(keys, row)) continue;
                next[row] = first[ids[row]];
                first[ids[row]] = row;
            }

            return (first, next);
        }

        var leftOut = new System.Collections.Generic.List<int>();
        var rightOut = new System.Collections.Generic.List<int>();
        void Add(int l, int r)
        {
            leftOut.Add(l);
            rightOut.Add(r);
        }

        if (how == "right")
        {
            var (first, next) = Chain(leftIds, leftKeys, grouper.Count);
            for (var r = 0; r < rightHeight; r++)
            {
                var l = AnyMissing(rightKeys, r) ? -1 : first[rightIds[r]];
                if (l < 0) Add(-1, r);
                for (; l >= 0; l = next[l]) Add(l, r);
            }

            return (leftOut, rightOut);
        }

        var (starts, links) = Chain(rightIds, rightKeys, grouper.Count);
        var used = how == "full" ? new bool[rightHeight] : null;
        for (var l = 0; l < leftHeight; l++)
        {
            var r = AnyMissing(leftKeys, l) ? -1 : starts[leftIds[l]];
            switch (how)
            {
                case "semi" when r >= 0:
                case "anti" when r < 0:
                    Add(l, -1);
                    break;
                case "semi" or "anti":
                    break;
                default:
                    if (r < 0 && how != "inner") Add(l, -1);
                    for (; r >= 0; r = links[r])
                    {
                        Add(l, r);
                        if (used is not null) used[r] = true;
                    }

                    break;
            }
        }

        if (used is not null)
            for (var r = 0; r < rightHeight; r++)
                if (!used[r]) Add(-1, r);
        return (leftOut, rightOut);
    }

    // ---- pivots

    private static FrameValue PivotedLonger(SExprBase value, SExprBase written, SExprBase rest)
    {
        const string function = "f/pivot-longer";
        var frame = FrameArgument(function, value, 0);
        if (written is not (VectorValue or List))
            throw Argument(1,
                $"{function}: expected a vector of column names, as #(:q1 :q2), but was given {Blame.Shown(written)}",
                "Type mismatch", $"this is {Blame.Describe(written)}", "Put the names in a vector, as #(:q1 :q2).");
        var wanted = ItemsOf(written, () => $"{function}: expected a vector of column names, as #(:q1 :q2)");
        if (wanted.Count == 0)
            throw Argument(1, $"{function} needs at least one column to turn into rows", "Missing columns",
                "this is empty", "Name the columns to turn into rows, as #(:q1 :q2).");
        var turned = new System.Collections.Generic.List<FrameColumn>();
        foreach (var name in wanted)
        {
            var column = ColumnArgument(function, frame, name, 1);
            if (turned.Contains(column))
                throw Argument(1, $"{function}: :{column.Name} is named twice", "Column named twice",
                    $":{column.Name} is here twice", "Name each column once.");
            turned.Add(column);
        }

        var options = Options(function, rest, 2, "names-to", "values-to");
        var kept = frame.Columns.Where(c => !turned.Contains(c)).ToList();
        var names = new HashSet<string>(kept.Select(c => c.Name), StringComparer.Ordinal);
        string Name(string option, string otherwise)
        {
            var (name, argument) = options.TryGetValue(option, out var given)
                ? (NameArgument(function, given.Value, given.Argument), given.Argument)
                : (otherwise, 1);
            return names.Add(name)
                ? name
                : throw Argument(argument, $"{function}: two columns would be named :{name}", "Two columns of one name",
                    $"there would be two :{name} columns", $"Give another name with :{option}.");
        }

        var (nameColumn, valueColumn) = (Name("names-to", "name"), Name("values-to", "value"));

        var (height, width) = (frame.Height, turned.Count);
        var rows = new int[checked(height * width)];
        var from = new int[rows.Length]; // where each value is once the turned columns are end to end
        var headings = new string[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            var (row, column) = (i / width, i % width);
            rows[i] = row;
            from[i] = column * height + row;
            headings[i] = turned[column].Name;
        }

        var values = FrameJoining.Concat(valueColumn, [.. turned.Select(c => ((FrameColumn?)c, height))]).Take(from);
        return new FrameValue(
            [.. kept.Select(c => c.Take(rows)), FrameColumn.Strings(nameColumn, headings, null), values], rows.Length);
    }

    private FrameValue PivotedWider(SExprBase value, SExprBase written)
    {
        const string function = "f/pivot-wider";
        var frame = FrameArgument(function, value, 0);
        var options = Options(function, written, 1, "names-from", "values-from", "combine");

        FrameColumn Needed(string option, string what)
        {
            if (!options.TryGetValue(option, out var given))
                throw Argument(-1, $"{function} needs :{option}, the column that holds the {what}", "Missing option",
                    $"no :{option} option", $"Add the column that holds the {what}, as :{option} :{frame.Columns[0].Name}.");
            return ColumnArgument(function, frame, given.Value, given.Argument);
        }

        var names = Needed("names-from", "names");
        var values = Needed("values-from", "values");
        if (names == values)
            throw Argument(options["values-from"].Argument,
                $"{function}: :names-from and :values-from are both :{names.Name}", "Column used twice",
                "this is the column of names too", "Choose another column for the values.");
        var kept = frame.Columns.Where(c => c != names && c != values).ToArray();

        FrameSummaryKind? summary = null;
        SExprBase? combine = null;
        if (options.TryGetValue("combine", out var how))
        {
            if (how.Value is KeywordValue { Name: var word } && Summaries.TryGetValue(word, out var kind)
                && kind != FrameSummaryKind.NDistinct)
                summary = kind;
            else if (IsFunction(how.Value)) combine = how.Value;
            else
                throw Argument(how.Argument,
                    $"{function}: :combine is a function or :sum, :mean, :min, :max, :median, :count, :first or :last, "
                    + $"but was given {Blame.Shown(how.Value)}",
                    "Unknown way to combine", "this is not a way to combine values",
                    (how.Value is KeywordValue near
                        ? NearName(near.Name, ["sum", "mean", "min", "max", "median", "count", "first", "last"])
                        : null)
                    ?? "Use :sum, :mean, :min, :max, :median, :count, :first, :last or a function of a vector.");
        }

        var rowGrouper = new FrameGrouper(kept.Length);
        var firstRows = new System.Collections.Generic.List<int>();
        var rowIds = rowGrouper.Add(kept, frame.Height, firstRows);
        var nameGrouper = new FrameGrouper(1);
        var firstNames = new System.Collections.Generic.List<int>();
        var nameIds = nameGrouper.Add([names], frame.Height, firstNames);

        var headings = new HashSet<string>(kept.Select(c => c.Name), StringComparer.Ordinal);
        var made = firstNames.Select(row =>
        {
            var name = names.IsMissing(row)
                ? throw Argument(options["names-from"].Argument,
                    $"{function}: :{names.Name} is missing in a row, so there is no name for its column",
                    "Missing column name", $":{names.Name} is nil in a row",
                    $"Drop those rows first, as (f/drop-missing df :{names.Name}).")
                : names[row] is KeywordValue keyword ? keyword.Name : FrameDisplay.CellText(names[row]);
            return headings.Add(name)
                ? name
                : throw Argument(options["names-from"].Argument, $"{function}: two columns would be named :{name}",
                    "Two columns of one name", $"a value here is already the name :{name}",
                    "Rename the other column with f/rename.");
        }).ToArray();

        var (height, width) = (rowGrouper.Count, made.Length);
        var cells = new int[frame.Height]; // the cell of the result that each row goes into
        var holds = new int[checked(height * width)]; // a row that goes into each cell
        Array.Fill(holds, -1);
        for (var row = 0; row < cells.Length; row++)
        {
            var cell = cells[row] = rowIds[row] * width + nameIds[row];
            if (holds[cell] >= 0 && summary is null && combine is null)
            {
                var where = kept.Append(names).Select(c => $":{c.Name} {c[row].ToSyntax()}").ToList();
                var said = where.Count == 1 ? where[0] : $"{string.Join(", ", where[..^1])} and {where[^1]}";
                throw Argument(-1, $"{function}: more than one row has {said}", "Two values for one cell",
                    $"rows share {said}", "Say how to combine them, as :combine :sum.");
            }

            holds[cell] = row;
        }

        FrameColumn combined;
        if (summary is { } chosen)
        {
            try
            {
                var summariser = FrameSummariser.For(
                    chosen, values, ":" + values.Name, Add, ToDouble, (a, b) => CompareValues(a, b));
                summariser.Add(values, cells, holds.Length);
                combined = summariser.Finish(holds.Length);
            }
            catch (EvalException e) when (!e.Position.IsKnown)
            {
                throw Argument(how.Argument, $"{function}: {e.Detail}", "Type mismatch",
                    $":{values.Name} is a {TypeName(values.Type)} column", "Use :count, :first or :last for it.");
            }
        }
        else if (combine is not null)
        {
            var groups = Enumerable.Range(0, holds.Length).Select(_ => new System.Collections.Generic.List<SExprBase>()).ToArray();
            for (var row = 0; row < cells.Length; row++) groups[cells[row]].Add(values[row]);
            combined = FrameColumn.Of("", [.. groups.Select(g =>
                g.Count == 0 ? NilValue.Instance : Invoke(combine, [VectorValue.Of(g)], default))]);
        }
        else
        {
            combined = values;
        }

        var columns = ImmutableArray.CreateBuilder<FrameColumn>();
        var taken = firstRows.ToArray();
        foreach (var column in kept) columns.Add(column.Take(taken));
        for (var n = 0; n < width; n++)
        {
            var from = new int[height];
            for (var r = 0; r < height; r++)
            {
                var cell = r * width + n;
                from[r] = holds[cell] < 0 ? -1 : summary is null && combine is null ? holds[cell] : cell;
            }

            columns.Add(combined.Take(from).Named(made[n]));
        }

        return new FrameValue(columns.ToImmutable(), height);
    }
}
