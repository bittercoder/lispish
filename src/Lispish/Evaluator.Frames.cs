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

        void Define(string name, int count, string signature, string doc, Func<IReadOnlyList<SExprBase>, SExprBase> body) =>
            DefineBuiltin(name, args => args.Count == count
                ? body(args)
                : throw new EvalException($"{name} takes {signature}", default), signature: signature, doc: doc);

        Define("%frame?", 1, "x", "True if x is a data frame.", args => Boolean(args[0] is FrameValue));
        Define("%frame-bundle", 2, "frame options", "What a frame is displayed as.", args => FrameBundle(args[0], args[1]));
        Define("%frame-columns", 1, "names-and-values", "A frame from column names and their values, in pairs.",
            args => FrameFromColumns(args[0]));
        Define("%frame-rows", 2, "names rows", "A frame from column names and rows of values.",
            args => FrameFromRows(args[0], args[1]));
        Define("%frame-from", 1, "items", "A frame from records, maps or .NET objects.", args => FrameFrom(args[0]));
        Define("%frame-height", 1, "frame", "The number of rows of a frame.",
            args => Numbers.Int(AsFrame("count", args[0]).Height));
        Define("%frame-shape", 1, "frame", "The numbers of rows and columns of a frame.", args =>
        {
            var frame = AsFrame("f/shape", args[0]);
            return VectorValue.Of([Numbers.Int(frame.Height), Numbers.Int(frame.Width)]);
        });
        Define("%frame-column-names", 1, "frame", "The names of a frame's columns, as keywords.", args =>
            VectorValue.Of(AsFrame("f/column-names", args[0]).Columns.Select(c => new KeywordValue(c.Name))));
        Define("%frame-column", 2, "frame name", "The values of a column of a frame, as a vector.", args =>
        {
            var column = Column("f/column", AsFrame("f/column", args[0]), args[1]);
            return VectorValue.Of(Enumerable.Range(0, column.Length).Select(i => column[i]));
        });
        Define("%frame-row", 2, "frame row", "A row of a frame as a map, or nil.", args =>
        {
            var frame = AsFrame("f/row", args[0]);
            var row = RowNumber("f/row", args[1]);
            return row >= 0 && row < frame.Height ? frame.Row((int)row) : NilValue.Instance;
        });
        Define("%frame-cell", 3, "frame row name", "A cell of a frame, or nil.", args =>
        {
            var column = Column("f/cell", AsFrame("f/cell", args[0]), args[2]);
            var row = RowNumber("f/cell", args[1]);
            return row >= 0 && row < column.Length ? column[(int)row] : NilValue.Instance;
        });
        Define("%frame-schema", 1, "frame", "A frame of the names and types of a frame's columns.", args =>
        {
            var columns = AsFrame("f/schema", args[0]).Columns;
            return new FrameValue([
                FrameColumn.Of("column", [.. columns.Select(c => new KeywordValue(c.Name))]),
                FrameColumn.Of("type", [.. columns.Select(c => new KeywordValue(TypeName(c.Type)))])
            ], columns.Length);
        });
    }

    // The bundle of a frame as show-frame draws it, from the options it was given.
    private static MapValue FrameBundle(SExprBase value, SExprBase written)
    {
        var grouped = value as GroupedFrameValue;
        var frame = grouped?.Frame ?? AsFrame("show-frame", value);
        var options = ItemsOf(written, () => "show-frame takes a frame, then options in pairs");
        if (options.Count % 2 != 0) throw new EvalException("show-frame takes a frame, then options in pairs", default);

        var limit = FrameDisplay.DefaultLimit;
        for (var i = 0; i < options.Count; i += 2)
        {
            if (options[i] is not KeywordValue { Name: "limit" })
                throw new EvalException($"show-frame: the only option is :limit, got {options[i].ToSyntax()}", default);
            limit = options[i + 1] switch
            {
                NilValue => int.MaxValue,
                IntValue { Value: >= 0 } rows => (int)Math.Min(rows.Value, int.MaxValue),
                var other => throw new EvalException(
                    $"show-frame: :limit is a number of rows, or nil for all, got {other.ToSyntax()}", default)
            };
        }

        var bundle = MapValue.Empty.Items.ToBuilder();
        bundle[new StringValue("text/plain")] = new StringValue(FrameDisplay.Text(frame, limit, grouped?.Summary));
        bundle[new StringValue("application/x-lispish-table")] = new StringValue(FrameDisplay.Table(frame, limit, grouped?.Summary));
        return new MapValue(bundle.ToImmutable());
    }

    private static string TypeName(FrameType type) => type.ToString().ToLowerInvariant();

    // What a frame error says: its kind, what to say at the caret, and what to do.
    private static Diagnostic Says(string title, string label, string? hint = null) =>
        new(title) { Primary = new Label(default, label), Hint = hint };

    private static EvalException Wrong(
        string message, SourcePosition at, string title, string label, string? hint = null) =>
        new(message, at) { Details = Says(title, label, hint) };

    private const string GroupedHint = "Summarise it with f/agg, or use the frame from before f/group-by.";

    // "Did you mean :units?" for a column's or an option's name that is near one there is.
    private static string? NearName(string name, IEnumerable<string> names) =>
        Suggest.DidYouMean([.. Suggest.Similar(name, names).Select(n => ":" + n)]);

    private static FrameValue AsFrame(string name, SExprBase value) => value switch
    {
        FrameValue frame => frame,
        GroupedFrameValue => throw EvalException.Blaming($"{name}: expected a frame, got a grouped frame",
            new Blame(0, name, "frame", value)
            {
                Fault = ("Grouped frame", "this is a grouped frame"),
                Hint = GroupedHint
            }),
        _ => throw EvalException.Blaming($"{name}: expected a frame, got {value.ToSyntax()}", new Blame(0, name, "frame", value))
    };

    private static FrameColumn Column(string function, FrameValue frame, SExprBase name)
    {
        var wanted = ColumnName(function, name);
        return frame.Column(wanted) ?? throw new EvalException(
            $"{function}: there is no column :{wanted}; the columns are {ColumnList(frame)}",
            default);
    }

    private static string ColumnName(string function, SExprBase name) => name switch
    {
        KeywordValue keyword => keyword.Name,
        StringValue text => text.Value,
        _ => throw new EvalException($"{function}: a column name is a keyword or a string, got {name.ToSyntax()}", default)
    };

    private static long RowNumber(string function, SExprBase row) => row is IntValue number
        ? number.Value
        : throw new EvalException($"{function}: a row number is an integer, got {row.ToSyntax()}", default);

    // Everything in a sequence, or an error of the given message where it is not one.
    private static System.Collections.Generic.List<SExprBase> ItemsOf(SExprBase value, Func<string> error)
    {
        if (value is not (NilValue or MapValue or SetValue or DotNetObject { Value: System.Collections.IEnumerable })
            && !Sequences.IsSequence(value))
            throw new EvalException(error(), default);
        var items = new System.Collections.Generic.List<SExprBase>();
        for (var rest = AsSequence(value, "frame", -1); rest.TryUncons(out var first, out var next); rest = next)
            items.Add(first);
        return items;
    }

    private static void RequireNewName(string function, HashSet<string> names, string name)
    {
        if (!names.Add(name)) throw new EvalException($"{function}: two columns are named :{name}", default);
    }

    private static FrameValue FrameFromColumns(SExprBase pairs)
    {
        const string function = "f/columns";
        var args = ItemsOf(pairs, () => $"{function} takes a name and its values in pairs");
        if (args.Count % 2 != 0) throw new EvalException($"{function} takes a name and its values in pairs", default);

        var names = new HashSet<string>(StringComparer.Ordinal);
        var columns = ImmutableArray.CreateBuilder<FrameColumn>(args.Count / 2);
        for (var i = 0; i < args.Count; i += 2)
        {
            var name = ColumnName(function, args[i]);
            RequireNewName(function, names, name);
            var values = args[i + 1];
            var items = ItemsOf(values, () => $"{function}: the values of column :{name} must be a sequence, got {values.ToSyntax()}");
            if (columns.Count > 0 && items.Count != columns[0].Length)
                throw new EvalException(
                    $"{function}: column :{name} has {Plural(items.Count, "value")}, but :{columns[0].Name} has {columns[0].Length}", default);
            columns.Add(FrameColumn.Of(name, items));
        }

        return new FrameValue(columns.ToImmutable(), columns.Count == 0 ? 0 : columns[0].Length);
    }

    private static FrameValue FrameFromRows(SExprBase header, SExprBase rows)
    {
        const string function = "f/rows";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var names = ItemsOf(header, () => $"{function}: expected a sequence of column names, got {header.ToSyntax()}")
            .Select(n => ColumnName(function, n)).ToList();
        foreach (var name in names) RequireNewName(function, seen, name);

        var items = ItemsOf(rows, () => $"{function}: expected a sequence of rows, got {rows.ToSyntax()}");
        var cells = names.Select(_ => new SExprBase[items.Count]).ToArray();
        for (var row = 0; row < items.Count; row++)
        {
            var written = items[row];
            var values = ItemsOf(written, () => $"{function}: row {row} must be a sequence of values, got {written.ToSyntax()}");
            if (values.Count != names.Count)
                throw new EvalException(
                    $"{function}: row {row} has {Plural(values.Count, "value")}, but there are {Plural(names.Count, "column")}", default);
            for (var i = 0; i < values.Count; i++) cells[i][row] = values[i];
        }

        return new FrameValue([.. names.Select((name, i) => FrameColumn.Of(name, cells[i]))], items.Count);
    }

    private static string Plural(int count, string word) => $"{count} {word}{(count == 1 ? "" : "s")}";

    // Each item is a row, as its names and values. The columns are the names in the order they are first seen, except
    // that where every item is a map, which has no order, they are sorted.
    private static FrameValue FrameFrom(SExprBase source)
    {
        if (source is FrameValue already) return already;
        const string function = "f/from";
        var items = ItemsOf(source, () => $"{function}: expected a sequence, got {source.ToSyntax()}");

        var names = new System.Collections.Generic.List<string>();
        var cells = new Dictionary<string, SExprBase[]>(StringComparer.Ordinal);
        var allMaps = true;
        for (var row = 0; row < items.Count; row++)
        {
            var (fields, ordered) = FieldsOf(function, items[row]);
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

    // The names and values of one item, and whether they are in an order of their own.
    private static (IEnumerable<(string, SExprBase)> Fields, bool Ordered) FieldsOf(string function, SExprBase item)
    {
        switch (item)
        {
            case RecordValue record:
                return (record.Type.Fields.Select((field, i) => (field, record.Values[i])), true);
            case MapValue map:
                return (Sorted(map.Items.Select(e => (ColumnName(function, e.Key), e.Value))), false);
            case DotNetObject { Value: System.Collections.IDictionary dictionary }:
                return (Sorted(Entries(dictionary).Select(e => (e.Key.ToString()!, DotNet.ToLispish(e.Value)))), false);
            case DotNetObject { Value: IEnumerable<KeyValuePair<string, object?>> pairs }:
                return (Sorted(pairs.Select(e => (e.Key, DotNet.ToLispish(e.Value)))), false);
            case DotNetObject { Value: var value } when MembersOf(value) is { Count: > 0 } members:
                return (members, true);
            default:
                throw new EvalException($"{function}: expected records, maps or .NET objects, got {item.ToSyntax()}", default);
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
