using System.Collections.Immutable;

namespace Lispish;

// f/describe, f/append, f/join and the pivots. Each is called from lib/frames.lsp by a function of the same arguments,
// so that an argument's place here says which one of the program's to underline (see CallFault).
public sealed partial class Evaluator
{
    private void DefineFrameCombining()
    {
        DefineFrameVerb("%frame-describe", "f/describe", args => Described(AsFrame("f/describe", args[0])),
            signature: ["frame"], doc: "A frame that describes the columns of a frame.");
        DefineFrameVerb("%frame-append", "f/append", args => Appended(ItemsOf(args[0])),
            signature: ["frames"], doc: "The rows of frames, one after another.");
        DefineFrameVerb("%frame-join", "f/join", args => Joined(args[0], args[1], args[2]),
            signature: ["left", "right", "options"], doc: "Two frames matched on key columns.");
        DefineFrameVerb("%frame-pivot-longer", "f/pivot-longer", args => PivotedLonger(args[0], args[1], args[2]),
            signature: ["frame", "columns", "options"], doc: "A frame with columns turned into rows.");
        DefineFrameVerb("%frame-pivot-wider", "f/pivot-wider", args => PivotedWider(args[0], args[1]),
            signature: ["frame", "options"], doc: "A frame with rows turned into columns.");
    }

    // The options that follow a function's other arguments, each with the place of its value among the arguments.
    private static Dictionary<string, (SExprBase Value, int Argument)> Options(
        string function, SExprBase written, int first, params string[] known)
    {
        var items = ItemsOf(written);
        var options = new Dictionary<string, (SExprBase, int)>(StringComparer.Ordinal);
        var list = known.Select(k => ":" + k).ToList();
        for (var i = 0; i < items.Count; i += 2)
        {
            if (items[i] is not KeywordValue keyword || !known.Contains(keyword.Name))
            {
                var word = items[i] as KeywordValue;
                var near = word is null ? null : Suggest.DidYouMeanKeyword(word.Name, known);
                throw EvalException.About(
                    $"{function}: there is no option {Blame.Shown(items[i])}; the options are {string.Join(" ", list)}",
                    new CallFault(Spot.Arg(first + i), "Unknown option", $"{function} has no {Blame.Shown(items[i])} option")
                    {
                        Hint = near ?? (known.Length == 1
                            ? $"Its only option is {list[0]}."
                            : $"Its options are {Suggest.Join(list)}."),
                        Rename = word is null ? null : (word.Name, Suggest.Similar(word.Name, known))
                    });
            }

            if (i + 1 == items.Count)
                throw About($"{function}: the option :{keyword.Name} has no value", Spot.Arg(first + i),
                    "Option without a value", "no value follows this", $"Put a value after :{keyword.Name}.");
            if (!options.TryAdd(keyword.Name, (items[i + 1], first + i + 1)))
                throw EvalException.About($"{function}: the option :{keyword.Name} is given twice",
                    new CallFault(Spot.Arg(first + i), "Option given twice", "this is here again")
                    {
                        Also = [(Spot.Arg(options[keyword.Name].Item2 - 1), "it was given here")],
                        Hint = $"Keep one :{keyword.Name}."
                    });
        }

        return options;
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
        var numeric = columns.Select(c => c.Type.IsNumeric()).ToList();
        var ordered = columns.Select((c, i) => numeric[i] || c.Type is FrameType.String or FrameType.Date).ToList();
        SExprBase[] Each(Func<FrameColumn, int, SExprBase> value) => [.. columns.Select(value)];
        SExprBase Of(FrameSummaryKind kind, FrameColumn column, bool applies) =>
            applies ? Summary(kind, column)[0] : NilValue.Instance;

        var present = columns.Select(c => Enumerable.Range(0, c.Length).Count(row => !c.IsMissing(row))).ToList();
        return new FrameValue([
            FrameColumn.Of("column", [.. names.Select(n => (SExprBase)new KeywordValue(n))]),
            FrameColumn.Of("type", [.. columns.Select(c => (SExprBase)new KeywordValue(c.Type.Name()))]),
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
        var frames = values.Select((v, i) => AsFrame("f/append", v, i)).ToArray();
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
        var left = AsFrame(function, first);
        var right = AsFrame(function, second, 1);
        var options = Options(function, written, 2, "on", "how", "suffix");

        var how = "inner";
        string[] kinds = ["inner", "left", "right", "full", "semi", "anti"];
        const string Kinds = ":how is :inner, :left, :right, :full, :semi or :anti.";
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
                : throw EvalException.About(
                    $"{function}: :how is :inner, :left, :right, :full, :semi or :anti, but was given {Blame.Shown(kind.Value)}",
                    new CallFault(Spot.Arg(kind.Argument), "Unknown kind of join", "this is not a kind of join")
                    {
                        Hint = Suggest.DidYouMeanKeyword(meant, kinds) ?? Kinds,
                        Rename = kind.Value is KeywordValue ? (meant, Suggest.Similar(meant, kinds)) : null
                    });
        }

        var suffix = "-right";
        if (options.TryGetValue("suffix", out var ending))
        {
            if (ending.Value is StringValue text && text.Value.Length > 0) suffix = text.Value;
            else
                throw About(
                    $"{function}: :suffix is a string that is not empty, but was given {Blame.Shown(ending.Value)}",
                    Spot.Arg(ending.Argument), "Type mismatch", $"this is {Blame.Describe(ending.Value)}",
                    "Give a string, such as :suffix \"-other\".");
        }

        if (!options.TryGetValue("on", out var on))
        {
            var shared = left.Columns.Select(c => c.Name).Where(n => right.Column(n) is not null).ToList();
            throw EvalException.About($"{function} needs :on, the columns to match, such as :on :id",
                new CallFault(Spot.Call, "Missing option", "no :on option")
                {
                    Hint = shared.Count switch
                    {
                        0 => "The two frames share no column name, so say which match, as :on {:left-name :right-name}.",
                        1 => $"Add the column to match, :on :{shared[0]}.",
                        _ => $"Add the columns to match, from those both frames have: {string.Join(" ", shared.Select(n => ":" + n))}."
                    },
                    Corrected = shared.Count != 1
                        ? null
                        : call => CallFault.Rewrite($"Both frames have :{shared[0]}. To match on it, write:", call,
                            call.Count - 1, $":on :{shared[0]}")
                });
        }

        // Each pair of names to match, and where each was written.
        var whole = Spot.Arg(on.Argument);
        var pairs = on.Value switch
        {
            KeywordValue or StringValue => [(on.Value, whole, on.Value, whole)],
            MapValue map =>
            [
                .. map.Items.Select(e => (e.Key, KeyOf(e.Key, on.Argument), e.Value, ValueOf(e.Key, on.Argument)))
            ],
            VectorValue vector => vector.Items
                .Select((n, i) => (n, Spot.Arg(on.Argument, i), n, Spot.Arg(on.Argument, i))).ToList(),
            _ => throw About(
                $"{function}: :on is a column name, a vector of them, or a map from the left frame's names to the right's, but was given {Blame.Shown(on.Value)}",
                whole, "Expected a column name", $"this is {Blame.Describe(on.Value)}",
                "Write :on :id, :on [:id :day] or :on {:customer :id}.")
        };
        if (pairs.Count == 0)
            throw About($"{function}: :on names no columns", whole, "Missing columns", "this is empty",
                "Name a column to match, as :on :id.");

        var keys = pairs.Select(p => (
            Left: JoinColumn(left, p.Item1, p.Item2, "left"),
            Right: JoinColumn(right, p.Item3, p.Item4, "right"),
            At: p.Item2)).ToList();
        var matchable = keys.Select(k =>
        {
            if (FrameJoining.Matchable(k.Left, k.Right) is { } found) return found;
            var message = $"{function} cannot match :{k.Left.Name}, {Article(k.Left.Type)} column, with :{k.Right.Name}, "
                + $"{Article(k.Right.Type)} column";
            var strings = k.Left.Type == FrameType.String || k.Right.Type == FrameType.String;
            var other = k.Left.Type == FrameType.String ? k.Right : k.Left;
            // str keeps a double's point, so its text would not match a key such as "6".
            var spelled = other.Type == FrameType.Double ? $"(format \"{{0}}\" :{other.Name})" : $"(str :{other.Name})";
            throw EvalException.About(message,
                new CallFault(k.At, "Type mismatch", $"{Article(k.Left.Type)} column and {Article(k.Right.Type)} column")
                {
                    Hint = strings
                        ? $"Make :{other.Name} a string first, with (f/with df :{other.Name} {spelled}) on its frame."
                        : "Make the two columns one type first with f/with.",
                    Corrected = !strings
                        ? null
                        : call => $"Make :{other.Name} a string first, on the {(k.Left.Type == FrameType.String ? "right" : "left")} frame:\n\n    "
                            + $"(f/with {Blame.Shown(call[k.Left.Type == FrameType.String ? 2 : 1])} :{other.Name} {spelled})"
                });
        }).ToList();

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
                throw About($"{function}: two columns would be named :{name}", Spot.Arg(1), "Two columns of one name",
                    $"its column would be named :{name}", "Give another :suffix, or rename a column with f/rename.");
            columns.Add(column.Take(rights).Named(name));
        }

        return new FrameValue(columns.ToImmutable(), lefts.Length);
    }

    private static Spot KeyOf(SExprBase key, int argument) =>
        SpelledName(key) is { } name ? Spot.Arg(argument, new MapKey(name)) : Spot.Arg(argument);

    private static Spot ValueOf(SExprBase key, int argument) =>
        SpelledName(key) is { } name ? Spot.Arg(argument, name) : Spot.Arg(argument);

    private static string? SpelledName(SExprBase value) => value switch
    {
        KeywordValue keyword => keyword.Name,
        StringValue text => text.Value,
        _ => null
    };

    private static FrameColumn JoinColumn(FrameValue frame, SExprBase name, Spot at, string side)
    {
        var wanted = ColumnName("f/join", name, at);
        return frame.Column(wanted) ?? throw UnknownColumn("f/join", frame, wanted, at, side);
    }

    private static string Article(FrameType type) =>
        type is FrameType.Int or FrameType.Any ? $"an {type.Name()}" : $"a {type.Name()}";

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
        var frame = AsFrame(function, value);
        if (written is not (VectorValue or List))
            throw EvalException.About(
                $"{function}: expected a vector of column names, as [:q1 :q2], but was given {Blame.Shown(written)}",
                new CallFault(Spot.Arg(1), "Type mismatch", $"this is {Blame.Describe(written)}")
                {
                    Hint = "Put the names in a vector, such as [:q1 :q2].",
                    Corrected = written is KeywordValue
                        ? call => CallFault.Rewrite("Put the names in a vector:", call, 1, $"[{Blame.Shown(call[2])}]")
                        : null
                });
        var wanted = ItemsOf(written);
        if (wanted.Count == 0)
            throw About($"{function} needs at least one column to turn into rows", Spot.Arg(1), "Missing columns",
                "this is empty", "Name the columns to turn into rows, such as [:q1 :q2].");
        var turned = new System.Collections.Generic.List<FrameColumn>();
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Spot.Arg(1, i);
            var name = ColumnName(function, wanted[i], at);
            var column = frame.Column(name) ?? throw UnknownColumn(function, frame, name, at);
            if (turned.IndexOf(column) is var before and >= 0)
                throw EvalException.About($"{function}: :{column.Name} is named twice",
                    new CallFault(at, "Column named twice", $":{column.Name} is here again")
                    {
                        Also = [(Spot.Arg(1, before), "it was named here")], Hint = "Name each column once."
                    });
            turned.Add(column);
        }

        var options = Options(function, rest, 2, "names-to", "values-to");
        var kept = frame.Columns.Where(c => !turned.Contains(c)).ToList();
        var names = new HashSet<string>(kept.Select(c => c.Name), StringComparer.Ordinal);
        string Name(string option, string otherwise)
        {
            var (name, argument) = options.TryGetValue(option, out var given)
                ? (ColumnName(function, given.Value, Spot.Arg(given.Argument)), given.Argument)
                : (otherwise, 1);
            return names.Add(name)
                ? name
                : throw About($"{function}: two columns would be named :{name}", Spot.Arg(argument),
                    "Two columns of one name", $"there would be two :{name} columns", $"Give another name with :{option}.");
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
        var frame = AsFrame(function, value);
        var options = Options(function, written, 1, "names-from", "values-from", "combine");

        FrameColumn Needed(string option, string what)
        {
            if (!options.TryGetValue(option, out var given))
            {
                var other = options.TryGetValue(option == "names-from" ? "values-from" : "names-from", out var found)
                    ? SpelledName(found.Value)
                    : null;
                var candidates = frame.Columns.Select(c => c.Name).Where(n => n != other).ToList();
                throw About($"{function} needs :{option}, the column that holds the {what}", Spot.Call, "Missing option",
                    $"no :{option} option",
                    $"Add :{option} and the column that holds the {what}, from {string.Join(" ", candidates.Select(n => ":" + n))}.");
            }

            var at = Spot.Arg(given.Argument);
            var name = ColumnName(function, given.Value, at);
            return frame.Column(name) ?? throw UnknownColumn(function, frame, name, at);
        }

        var names = Needed("names-from", "names");
        var values = Needed("values-from", "values");
        if (names == values)
            throw EvalException.About($"{function}: :names-from and :values-from are both :{names.Name}",
                new CallFault(Spot.Arg(options["values-from"].Argument), "Column used twice", "this is the column of names too")
                {
                    Also = [(Spot.Arg(options["names-from"].Argument), "the names come from it")],
                    Hint = "Choose another column for the values."
                });
        var kept = frame.Columns.Where(c => c != names && c != values).ToArray();

        FrameSummaryKind? summary = null;
        SExprBase? combine = null;
        string[] ways = ["sum", "mean", "min", "max", "median", "count", "first", "last"];
        if (options.TryGetValue("combine", out var how))
        {
            if (how.Value is KeywordValue { Name: var word } && Summaries.TryGetValue(word, out var kind)
                && kind != FrameSummaryKind.NDistinct)
                summary = kind;
            else if (DotNet.IsFunction(how.Value)) combine = how.Value;
            else
                throw EvalException.About(
                    $"{function}: :combine is a function or :sum, :mean, :min, :max, :median, :count, :first or :last, "
                    + $"but was given {Blame.Shown(how.Value)}",
                    new CallFault(Spot.Arg(how.Argument), "Unknown way to combine", "this is not a way to combine values")
                    {
                        Hint = (how.Value is KeywordValue near ? Suggest.DidYouMeanKeyword(near.Name, ways) : null)
                            ?? "Use :sum, :mean, :min, :max, :median, :count, :first, :last or a function of a vector.",
                        Rename = how.Value is KeywordValue way ? (way.Name, Suggest.Similar(way.Name, ways)) : null
                    });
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
            var namesAt = Spot.Arg(options["names-from"].Argument);
            var name = names.IsMissing(row)
                ? throw About($"{function}: :{names.Name} is missing in a row, so there is no name for its column", namesAt,
                    "Missing column name", $":{names.Name} is nil in a row",
                    $"Drop those rows first, with (f/drop-missing df :{names.Name}).")
                : names[row] is KeywordValue keyword ? keyword.Name : FrameDisplay.CellText(names[row]);
            return headings.Add(name)
                ? name
                : throw About($"{function}: two columns would be named :{name}", namesAt, "Two columns of one name",
                    $"a value here is already the name :{name}", $"Rename the column :{name} first, with f/rename.");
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
                var way = values.Type.IsNumeric() ? "sum" : "first";
                throw EvalException.About($"{function}: more than one row has {said}",
                    new CallFault(Spot.Call, "Two values for one cell", $"rows share {said}")
                    {
                        Hint = $"Say how to combine their values, with :combine :{way}.",
                        Corrected = call => CallFault.Rewrite("Say how to combine their values, for example:", call,
                            call.Count - 1, $":combine :{way}")
                    });
            }

            holds[cell] = row;
        }

        FrameColumn combined;
        EvalException? broke = null;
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
                (broke, combined) = (e, null!);
            }

            // Thrown out of the catch, so that it is placed here.
            if (broke is not null)
                throw About($"{function}: {broke.Detail}", Spot.Arg(how.Argument), "Type mismatch",
                    $":{values.Name} is a {values.Type.Name()} column", "Use :count, :first or :last for it.");
        }
        else if (combine is not null)
        {
            var members = Members(cells, holds.Length);
            combined = FrameColumn.Of("", [.. Enumerable.Range(0, holds.Length).Select(cell =>
                members.Of(cell) is { IsEmpty: false } shared
                    ? Combined(combine, VectorOf(values, shared), how.Argument)
                    : NilValue.Instance)]);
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

    // What the :combine function makes of the values of one cell. An error of it that has no place of its own, as when it
    // is a built-in or takes the wrong number of arguments, goes where the function was given.
    private SExprBase Combined(SExprBase combine, SExprBase values, int argument)
    {
        EvalException broke;
        try
        {
            return Invoke(combine, [values], default);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            broke = e;
        }

        var said = FailedIn(broke, "f/pivot-wider: the :combine function failed", "this :combine function failed",
            "f/pivot-wider calls it with one argument, a vector of the values that share a cell, such as (fn [values] (first values)).");
        throw EvalException.About(said.Message,
            new CallFault(Spot.Arg(argument), said.Shown.Title, said.Shown.Primary!.Text!)
            {
                Hint = said.Shown.Hint, Whole = said.Shown
            }, broke.InnerException);
    }
}
