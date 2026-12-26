using System.Collections.Immutable;
using System.Reflection;

namespace Lispish;

// Data frames (see Frames/). What a program calls is in lib/frames.lsp, which these are the insides of. Their names start
// with %, so that they are not listed.
public sealed partial class Evaluator
{
    private void DefineFrames()
    {
        DefineFrameExpressions();
        DefineFrameVerbs();
        DefineFrameSummaries();
        DefineFrameCombining();
        DefineFrameChannels();
        DefineFramePlans();
        DefineFrameSinks();
        DefineFrameCharts();
        DefineDuck();

        DefineBuiltin("%frame?",
            args => Boolean(args[0] is FrameValue),
            signature: "x", doc: "True if x is a data frame.");
        DefineBuiltin("%frame-bundle",
            args => FrameBundle(args[0], args[1]),
            signature: "frame options", doc: "What a frame is displayed as.");
        DefineBuiltin("%frame-columns",
            args => FrameFromColumns(args[0]),
            signature: "names-and-values", doc: "A frame from column names and their values, in pairs.");
        DefineBuiltin("%frame-rows",
            args => FrameFromRows(args[0], args[1]),
            signature: "names rows", doc: "A frame from column names and rows of values.");
        DefineBuiltin("%frame-from",
            args => FrameFrom(args[0]),
            signature: "items", doc: "A frame from records, maps or .NET objects.");
        DefineBuiltin("%frame-height",
            args => Numbers.Int(AsFrame("count", args[0]).Height),
            signature: "frame", doc: "The number of rows of a frame.");
        DefineBuiltin("%frame-shape", args =>
        {
            var frame = AsFrame("f/shape", args[0]);
            return VectorValue.Of([Numbers.Int(frame.Height), Numbers.Int(frame.Width)]);
        },
            signature: "frame", doc: "The numbers of rows and columns of a frame.");
        DefineBuiltin("%frame-column-names",
            args =>
            VectorValue.Of(AsFrame("f/column-names", args[0]).Columns.Select(c => new KeywordValue(c.Name))),
            signature: "frame", doc: "The names of a frame's columns, as keywords.");
        DefineBuiltin("%frame-column", args =>
        {
            var column = Column("f/column", AsFrame("f/column", args[0]), args[1], 1);
            return VectorValue.Of(Enumerable.Range(0, column.Length).Select(i => column[i]));
        },
            signature: "frame name", doc: "The values of a column of a frame, as a vector.");
        DefineBuiltin("%frame-row", args =>
        {
            var frame = AsFrame("f/row", args[0]);
            var row = RowNumber("f/row", args[1], 1);
            return row >= 0 && row < frame.Height ? frame.Row((int)row) : NilValue.Instance;
        },
            signature: "frame row", doc: "A row of a frame as a map, or nil.");
        DefineBuiltin("%frame-cell", args =>
        {
            var frame = AsFrame("f/cell", args[0]);
            // The row and the column are easily given the other way round.
            if (args[1] is KeywordValue column0 && args[2] is IntValue)
                throw EvalException.About($"f/cell: the row comes before the column, but was given {column0.ToSyntax()}",
                    new CallFault(Spot.Arg(1), "Expected a row number", "this is a Keyword")
                    {
                        Hint = "Give the row first, then the column, such as (f/cell t 0 :units).",
                        Corrected = call => call.Count != 4 ? null
                            : $"Did you mean:\n\n    (f/cell {Blame.Shown(call[1])} {Blame.Shown(call[3])} {Blame.Shown(call[2])})"
                    });
            var row = RowNumber("f/cell", args[1], 1);
            var column = Column("f/cell", frame, args[2], 2);
            return row >= 0 && row < column.Length ? column[(int)row] : NilValue.Instance;
        },
            signature: "frame row name", doc: "A cell of a frame, or nil.");
        DefineBuiltin("%frame-schema", args =>
        {
            var columns = AsFrame("f/schema", args[0]).Columns;
            return new FrameValue([
                FrameColumn.Of("column", [.. columns.Select(c => new KeywordValue(c.Name))]),
                FrameColumn.Of("type", [.. columns.Select(c => new KeywordValue(c.Type.Name()))])
            ], columns.Length);
        },
            signature: "frame", doc: "A frame of the names and types of a frame's columns.");
    }

    // The bundle of a frame as show-frame draws it, from the options it was given.
    private static MapValue FrameBundle(SExprBase value, SExprBase written)
    {
        var grouped = value as GroupedFrameValue;
        var frame = grouped?.Frame ?? AsFrame("show-frame", value);
        var options = Options("show-frame", written, 1, "limit");

        var limit = FrameDisplay.DefaultLimit;
        if (options.TryGetValue("limit", out var given))
            limit = given.Value switch
            {
                NilValue => int.MaxValue,
                IntValue { Value: >= 0 } rows => (int)Math.Min(rows.Value, int.MaxValue),
                var other => throw About(
                    $"show-frame: :limit is a number of rows, or nil for all, but was given {Blame.Shown(other)}",
                    Spot.Arg(given.Argument), "Bad number of rows",
                    other is IntValue ? "this is less than 0" : $"this is {Blame.Describe(other)}",
                    "Give 0 or more, or :limit nil to show every row.")
            };

        var bundle = MapValue.Empty.Items.ToBuilder();
        bundle[new StringValue("text/plain")] = new StringValue(FrameDisplay.Text(frame, limit, grouped?.Summary));
        bundle[new StringValue("application/x-lispish-table")] = new StringValue(FrameDisplay.Table(frame, limit, grouped?.Summary));
        return new MapValue(bundle.ToImmutable());
    }

    // What an error says at a place that is known: its kind, what to say at the caret, and what to do.
    private static Diagnostic Says(string title, string label, string? hint = null) =>
        new(title) { Primary = new Label(default, label), Hint = hint };

    private static EvalException Wrong(string message, SourcePosition at, string title, string label, string? hint = null,
        Exception? cause = null) =>
        new(message, at, cause) { Details = Says(title, label, hint) with { Text = message }, InExpansion = true };

    // An error about a part of the call of a function of lispish.frames, or of show-frame.
    private static EvalException About(string message, Spot at, string title, string label, string? hint = null) =>
        EvalException.About(message, new CallFault(at, title, label) { Hint = hint });

    // What to say of an error from a function that the program gave to a frame verb, which has no place of its own.
    private static (string Message, Diagnostic Shown) FailedIn(EvalException error, string what, string label, string hint)
    {
        var message = $"{what}: {error.Detail}";
        var known = error.Blame is not null || error.Details is not null || error.Explain is not null;
        known |= error.Fault is not null;
        var inner = (error.Fault as CallFault)?.Explain(error.Detail, null) ?? error.Blame?.Explain(false) ?? error.Diagnostic;
        return (message, inner with
        {
            Title = known ? inner.Title : "Error in a function", Primary = new Label(default, label), Text = message,
            Hint = hint
        });
    }

    private const string GroupedHint = "Summarise it with f/agg, or use the frame from before f/group-by.";

    // The frame that an argument of a function is, or an error that says what was given instead.
    private static FrameValue AsFrame(string function, SExprBase value, int argument = 0) => value switch
    {
        FrameValue frame => frame,
        LazyFrameValue => throw About($"{function}: expected a frame, but was given a lazy plan", Spot.Arg(argument),
            "Lazy plan", "this is a plan that has not run", "Run it first, with (f/collect plan)."),
        GroupedFrameValue => throw About($"{function}: expected a frame, but was given a grouped frame",
            Spot.Arg(argument), "Grouped frame", "this is a grouped frame", GroupedHint),
        _ => throw NotAFrame(function, value, argument, "a frame", "Make one with f/columns, f/rows, f/from or f/read.")
    };

    private static EvalException NotAFrame(
        string function, SExprBase value, int argument, string expected, string hint) =>
        EvalException.About($"{function}: expected {expected}, but was given {Blame.Shown(value)}",
            new CallFault(Spot.Arg(argument), "Expected a frame", $"this is {Blame.Describe(value)}")
            {
                Hint = value switch
                {
                    StringValue => "To read a file, use f/read. To read text, use a parser such as f/parse-csv.",
                    ChanValue => "For a frame of what the channel gives, use (await (f/from-chan ch)).",
                    _ => hint
                },
                // Data that f/from takes is only a call away from being a frame.
                Corrected = value is VectorValue or List
                    ? call => CallFault.Rewrite("Make a frame of it with f/from:", call, argument,
                        $"(f/from {Blame.Shown(call[argument + 1])})")
                    : null
            });

    private static FrameColumn Column(string function, FrameValue frame, SExprBase name, int argument)
    {
        var wanted = ColumnName(function, name, Spot.Arg(argument));
        return frame.Column(wanted) ?? throw UnknownColumn(function, frame, wanted, Spot.Arg(argument));
    }

    private static EvalException UnknownColumn(
        string function, FrameValue frame, string wanted, Spot at, string? side = null)
    {
        var columns = frame.Columns.Select(c => c.Name).ToList();
        return EvalException.About(side is null
                ? $"{function}: there is no column :{wanted}; the columns are {ColumnList(frame)}"
                : $"{function}: the {side} frame has no column :{wanted}; its columns are {ColumnList(frame)}",
            new CallFault(at, "Unknown column", $"the {(side is null ? "" : side + " ")}frame has no :{wanted} column")
            {
                Hint = Suggest.DidYouMeanKeyword(wanted, columns) ?? OneOfColumns(frame),
                Rename = (wanted, Suggest.Similar(wanted, columns))
            });
    }

    private static string OneOfColumns(FrameValue frame) => frame.Width == 0
        ? "The frame has no columns."
        : $"Use {Suggest.Join([.. frame.Columns.Select(c => ":" + c.Name)], "or")}.";

    private static string ColumnName(string function, SExprBase name, Spot at) => name switch
    {
        KeywordValue keyword => keyword.Name,
        StringValue text => text.Value,
        _ => throw BadName(function, name, at)
    };

    private static EvalException BadName(string function, SExprBase name, Spot at) =>
        About($"{function}: a column name is a keyword or a string, but was given {Blame.Shown(name)}", at,
            "Expected a column name", $"this is {Blame.Describe(name)}",
            name is VectorValue or List
                ? "Write the names one by one, not in a vector or a list, such as :fruit :units."
                : "Name a column, such as :units or \"Unit Price\".");

    private static long RowNumber(string function, SExprBase row, int argument) => row is IntValue number
        ? number.Value
        : throw About($"{function}: a row number is an integer, counting from 0, but was given {Blame.Shown(row)}",
            Spot.Arg(argument), "Expected a row number", $"this is {Blame.Describe(row)}",
            "Give the number of the row, such as 0 for the first.");

    private static bool IsItems(SExprBase value) =>
        value is NilValue or MapValue or SetValue or DotNetObject { Value: System.Collections.IEnumerable }
        || Sequences.IsSequence(value);

    // Everything in a sequence.
    private static System.Collections.Generic.List<SExprBase> ItemsOf(SExprBase value)
    {
        var items = new System.Collections.Generic.List<SExprBase>();
        for (var rest = AsSequence(value, "frame", -1); rest.TryUncons(out var first, out var next); rest = next)
            items.Add(first);
        return items;
    }

    private static void RequireNewName(
        string function, Dictionary<string, Spot> names, string name, Spot at, string hint)
    {
        if (names.TryAdd(name, at)) return;
        throw EvalException.About($"{function}: two columns are named :{name}",
            new CallFault(at, "Two columns of one name", $"a second :{name} column")
            {
                Also = [(names[name], $"the first :{name} is here")], Hint = hint
            });
    }

    private static FrameValue FrameFromColumns(SExprBase pairs)
    {
        const string function = "f/columns";
        var args = ItemsOf(pairs);

        var names = new Dictionary<string, Spot>(StringComparer.Ordinal);
        var columns = ImmutableArray.CreateBuilder<FrameColumn>(args.Count / 2);
        for (var i = 0; i < args.Count; i += 2)
        {
            var name = ColumnName(function, args[i], Spot.Arg(i));
            if (i + 1 == args.Count)
                throw About($"{function} takes a name and its values in pairs, but :{name} has no values",
                    Spot.Arg(i), "Name without values", $"no values follow :{name}",
                    $"Put its values after it, such as :{name} #(1 2).");
            RequireNewName(function, names, name, Spot.Arg(i), "Give each column its own name.");

            var values = args[i + 1];
            if (!IsItems(values))
            {
                var vector = $"#({Blame.Shown(values)})";
                throw EvalException.About(
                    $"{function}: the values of column :{name} are a sequence, but were given {Blame.Shown(values)}",
                    new CallFault(Spot.Arg(i + 1), "Expected a sequence of values", $"this is {Blame.Describe(values)}")
                    {
                        Hint = $"Put the values in a vector, such as {vector}.",
                        Corrected = call => CallFault.Rewrite("For a column of one value, write:", call, i + 1,
                            $"#({Blame.Shown(call[i + 2])})")
                    });
            }

            var items = ItemsOf(values);
            if (columns.Count > 0 && items.Count != columns[0].Length)
                throw DifferentLengths(function, name, items.Count, columns[0].Name, columns[0].Length, i + 1);
            columns.Add(FrameColumn.Of(name, items));
        }

        return new FrameValue(columns.ToImmutable(), columns.Count == 0 ? 0 : columns[0].Length);
    }

    // The values of a column are fewer or more than those of the first, whose values are the second argument.
    private static EvalException DifferentLengths(
        string function, string name, int count, string first, int wanted, int argument)
    {
        var missing = wanted - count;
        var nils = missing is > 0 and <= 5 ? string.Concat(Enumerable.Repeat(" nil", missing)) : null;
        return EvalException.About(
            $"{function}: column :{name} needs {Suggest.Plural(wanted, "value")}, one per row like :{first}, but it has {count}",
            new CallFault(Spot.Arg(argument), "Columns of different lengths", $"{Suggest.Plural(count, "value")} for :{name}")
            {
                Also = [(Spot.Arg(1), $"{Suggest.Plural(wanted, "value")}, one per row")],
                Hint = missing > 0
                    ? $"Add {(missing == 1 ? "a value" : $"{missing} values")} to :{name}, or nil where there is none."
                    : $"Take {Suggest.Plural(-missing, "value")} out of :{name}, or give :{first} {-missing} more.",
                Corrected = call => nils is not null && call[argument + 1] is VectorValue vector
                    ? CallFault.Rewrite($"Add the {(missing == 1 ? "value" : "values")} to :{name}, or nil where there is none:",
                        call, argument, Blame.Shown(vector) is var shown && vector.Count == 0
                            ? $"#({nils[1..]})"
                            : shown[..^1] + nils + ")")
                    : null
            });
    }

    private static FrameValue FrameFromRows(SExprBase header, SExprBase rows)
    {
        const string function = "f/rows";
        var seen = new Dictionary<string, Spot>(StringComparer.Ordinal);
        if (!IsItems(header))
            throw About($"{function}: the column names are a sequence, but were given {Blame.Shown(header)}", Spot.Arg(0),
                "Expected column names", $"this is {Blame.Describe(header)}", "Write the names in a vector, such as #(:fruit :units).");
        var names = ItemsOf(header).Select((n, i) => ColumnName(function, n, Spot.Arg(0, i))).ToList();
        for (var i = 0; i < names.Count; i++)
            RequireNewName(function, seen, names[i], Spot.Arg(0, i), "Give each column its own name.");

        if (!IsItems(rows))
            throw About($"{function}: the rows are a sequence, but were given {Blame.Shown(rows)}", Spot.Arg(1),
                "Expected rows", $"this is {Blame.Describe(rows)}",
                "Write a vector of rows, each a vector of values, such as #(#(\"apple\" 1) #(\"pear\" 2)).");
        var items = ItemsOf(rows);
        var cells = names.Select(_ => new SExprBase[items.Count]).ToArray();
        for (var row = 0; row < items.Count; row++)
        {
            var written = items[row];
            if (!IsItems(written))
                throw About($"{function}: row {row} is a sequence of values, but was given {Blame.Shown(written)}",
                    Spot.Arg(1, row), "Expected a row", $"this is {Blame.Describe(written)}",
                    $"Put each row in a vector, such as #({Blame.Shown(written)}) for this one.");
            var values = ItemsOf(written);
            if (values.Count != names.Count)
                throw RowOfWrongLength(function, row, values.Count, names.Count);
            for (var i = 0; i < values.Count; i++) cells[i][row] = values[i];
        }

        return new FrameValue([.. names.Select((name, i) => FrameColumn.Of(name, cells[i]))], items.Count);
    }

    private static EvalException RowOfWrongLength(string function, int row, int count, int width)
    {
        var missing = width - count;
        return EvalException.About(
            $"{function}: row {row} needs {Suggest.Plural(width, "value")}, one per column, but it has {count}",
            new CallFault(Spot.Arg(1, row), "Row of the wrong length", Suggest.Plural(count, "value"))
            {
                Also = [(Spot.Arg(0), Suggest.Plural(width, "column name"))],
                Hint = missing > 0
                    ? $"Add {(missing == 1 ? "a value" : $"{missing} values")} to row {row}, or nil where there is none."
                    : $"Take {Suggest.Plural(-missing, "value")} out of row {row}, or add {(-missing == 1 ? "a column name" : "column names")}."
            });
    }

    // Each item is a row, as its names and values. The columns are the names in the order they are first seen, except
    // that where every item is a map, which has no order, they are sorted.
    private static FrameValue FrameFrom(SExprBase source)
    {
        if (source is FrameValue already) return already;
        const string function = "f/from";
        if (source is MapValue { Items.Count: > 0 })
            throw EvalException.About($"{function}: expected a sequence of rows, but was given a map {Blame.Shown(source)}",
                new CallFault(Spot.Arg(0), "Expected a sequence", "this is a map")
                {
                    Hint = "For a column for each key, use f/columns, such as (f/columns :a #(1 2)).",
                    Corrected = call => call[1] is MapValue map
                        ? "For a column for each key, write:\n\n    (f/columns "
                            + string.Join(' ', map.Items.SelectMany(e => new[] { e.Key, e.Value }).Select(Blame.Shown)) + ")"
                        : null
                });
        if (!IsItems(source))
            throw About($"{function}: expected a sequence of records, maps or .NET objects, but was given {Blame.Shown(source)}",
                Spot.Arg(0), "Expected a sequence", $"this is {Blame.Describe(source)}",
                source is LazyFrameValue ? "Run a lazy plan with (f/collect plan)."
                : source is ChanValue
                    ? "For a frame of what the channel gives, use (await (f/from-chan ch))."
                    : "Give a vector of maps, such as #({:fruit \"apple\"} {:fruit \"pear\"}).");
        var items = ItemsOf(source);

        var names = new System.Collections.Generic.List<string>();
        var cells = new Dictionary<string, SExprBase[]>(StringComparer.Ordinal);
        var allMaps = true;
        for (var row = 0; row < items.Count; row++)
        {
            if (items[row] is MapValue keyed && keyed.Items.Keys.FirstOrDefault(k => k is not (KeywordValue or StringValue)) is { } odd)
                throw About($"{function}: a column name is a keyword or a string, but a map has the key {Blame.Shown(odd)}",
                    Spot.Arg(0, row), "Expected a column name", $"a key of this is {Blame.Describe(odd)}",
                    "Use keywords or strings as the keys, such as {:units 1}.");
            var (fields, ordered) = FieldsOf(function, items[row], Spot.Arg(0, row))
                ?? throw NotARow(source, items[row], row);
            allMaps &= !ordered;
            foreach (var (name, value) in fields)
            {
                if (!cells.TryGetValue(name, out var column))
                {
                    names.Add(name);
                    cells[name] = column = new SExprBase[items.Count];
                    Array.Fill(column, NilValue.Instance);
                }

                column[row] = value;
            }
        }

        if (allMaps) names.Sort(StringComparer.Ordinal);
        return new FrameValue([.. names.Select(name => FrameColumn.Of(name, cells[name]))], items.Count);
    }

    private static EvalException NotARow(SExprBase source, SExprBase item, int row) =>
        EvalException.About($"f/from: each item is a record, a map or a .NET object, but item {row} is {Blame.Shown(item)}",
            new CallFault(Spot.Arg(0, row), "Expected a record or a map", $"this is {Blame.Describe(item)}")
            {
                Hint = "Make each item a map, such as {:value 1}, or give plain values to f/columns as one column.",
                Corrected = source is not VectorValue vector
                    || vector.Items.Any(i => i is not (IntValue or DoubleValue or StringValue or DecimalValue))
                    ? null
                    : call => $"For one column of these values, write:\n\n    (f/columns :value {Blame.Shown(call[1])})"
            });

    // The names and values of one item, and whether they are in an order of their own, or null where it has none.
    private static (IEnumerable<(string, SExprBase)> Fields, bool Ordered)? FieldsOf(
        string function, SExprBase item, Spot at)
    {
        switch (item)
        {
            case RecordValue record:
                return (record.Type.Fields.Select((field, i) => (field, record.Values[i])), true);
            case MapValue map:
                return (Sorted(map.Items.Select(e => (ColumnName(function, e.Key, at), e.Value))), false);
            case DotNetObject { Value: System.Collections.IDictionary dictionary }:
                return (Sorted(Entries(dictionary).Select(e => (e.Key.ToString()!, DotNet.ToLispish(e.Value)))), false);
            case DotNetObject { Value: IEnumerable<KeyValuePair<string, object?>> pairs }:
                return (Sorted(pairs.Select(e => (e.Key, DotNet.ToLispish(e.Value)))), false);
            case DotNetObject { Value: var value } when MembersOf(value) is { Count: > 0 } members:
                return (members, true);
            default:
                return null;
        }

        static IEnumerable<(string, SExprBase)> Sorted(IEnumerable<(string Name, SExprBase Value)> fields) =>
            fields.OrderBy(f => f.Name, StringComparer.Ordinal).ToList();

        static IEnumerable<System.Collections.DictionaryEntry> Entries(System.Collections.IDictionary dictionary)
        {
            var entries = dictionary.GetEnumerator();
            while (entries.MoveNext()) yield return entries.Entry;
        }
    }

    // The public properties of a .NET object, or its public fields where it has none, as a tuple does.
    private static System.Collections.Generic.List<(string, SExprBase)> MembersOf(object value)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var properties = value.GetType().GetProperties(flags)
            .Where(p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0)
            .Select(p => (p.Name, DotNet.ToLispish(p.GetValue(value))))
            .ToList();
        return properties.Count > 0
            ? properties
            : value.GetType().GetFields(flags).Select(f => (f.Name, DotNet.ToLispish(f.GetValue(value)))).ToList();
    }
}
