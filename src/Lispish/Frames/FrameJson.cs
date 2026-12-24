using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Lispish;

/// <summary>A piece of the data a frame is made from, which is JSON or Lispish's own values of the same shapes.</summary>
internal abstract class FrameData
{
    /// <summary>The names and values, if it is an object or a map.</summary>
    public abstract IReadOnlyList<(string Name, FrameData Value)>? Fields { get; }

    /// <summary>The items, if it is an array or a sequence.</summary>
    public abstract IReadOnlyList<FrameData>? Items { get; }

    /// <summary>It as the value of a cell.</summary>
    public abstract SExprBase Value { get; }

    /// <summary>It as text, to be read as a type that was asked for.</summary>
    public virtual string? Written => FrameText.Write(Value);
}

internal sealed class JsonData(JsonElement element) : FrameData
{
    public override IReadOnlyList<(string Name, FrameData Value)>? Fields => element.ValueKind == JsonValueKind.Object
        ? [.. element.EnumerateObject().Select(p => (p.Name, (FrameData)new JsonData(p.Value)))]
        : null;

    public override IReadOnlyList<FrameData>? Items => element.ValueKind == JsonValueKind.Array
        ? [.. element.EnumerateArray().Select(e => (FrameData)new JsonData(e))]
        : null;

    public override SExprBase Value => Convert(element);

    // A number as it was written, so that a decimal keeps its places and a code its zeros.
    public override string? Written => element.ValueKind == JsonValueKind.Number ? element.GetRawText() : base.Written;

    private static SExprBase Convert(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.True => BooleanValue.True,
        JsonValueKind.False => BooleanValue.False,
        JsonValueKind.String => new StringValue(element.GetString()!),
        JsonValueKind.Number => Number(element),
        JsonValueKind.Array => VectorValue.Of(element.EnumerateArray().Select(Convert)),
        JsonValueKind.Object => Map(element),
        _ => NilValue.Instance
    };

    private static SExprBase Number(JsonElement element)
    {
        var text = element.GetRawText();
        if (text.AsSpan().ContainsAny('.', 'e', 'E')) return new DoubleValue(element.GetDouble());
        return element.TryGetInt64(out var whole)
            ? Numbers.Int(whole)
            : Numbers.Integer(BigInteger.Parse(text, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static MapValue Map(JsonElement element)
    {
        var map = MapValue.Empty.Items.ToBuilder();
        foreach (var property in element.EnumerateObject())
            map[new KeywordValue(property.Name)] = Convert(property.Value);
        return new MapValue(map.ToImmutable());
    }
}

/// <summary>Lispish's own maps, records and sequences, read as JSON's objects and arrays are.</summary>
internal sealed class LispData(SExprBase value, Func<SExprBase, IReadOnlyList<(string, SExprBase)>?> fields,
    Func<SExprBase, IReadOnlyList<SExprBase>?> items) : FrameData
{
    public override IReadOnlyList<(string Name, FrameData Value)>? Fields =>
        fields(value) is { } found ? [.. found.Select(f => (f.Item1, (FrameData)new LispData(f.Item2, fields, items)))] : null;

    public override IReadOnlyList<FrameData>? Items =>
        items(value) is { } found ? [.. found.Select(i => (FrameData)new LispData(i, fields, items))] : null;

    public override SExprBase Value => value;
}

/// <summary>Reading a frame from JSON or data of its shapes, and writing one as JSON.</summary>
internal static class FrameJson
{
    public static FrameValue Parse(string json, FrameReading reading)
    {
        JsonDocument document;
        JsonException? failure = null;
        try
        {
            document = JsonDocument.Parse(json.AsMemory(json.StartsWith('\uFEFF') ? 1 : 0));
        }
        catch (JsonException e)
        {
            (failure, document) = (e, null!);
        }

        if (failure is not null)
        {
            // The message ends with where it was, counting from 0.
            var at = failure.Message.IndexOf(" LineNumber:", StringComparison.Ordinal);
            var message = at < 0 ? failure.Message : failure.Message[..at];
            var line = (failure.LineNumber ?? 0) + 1;
            throw EvalException.About($"{reading.Function}: line {line}: this is not JSON that can be read: {message}",
                new CallFault(Spot.Arg(0), "Bad JSON", $"line {line} of this is not JSON")
                {
                    Hint = $"Check line {line}: names and text go in double quotes, and no comma follows the last item."
                }, failure);
        }

        using (document) return From(new JsonData(document.RootElement), reading);
    }

    /// <summary>
    /// A frame from an array of objects, an array of arrays whose first is the names, an object of columns and rows, or an
    /// object of a column's values by its name.
    /// </summary>
    public static FrameValue From(FrameData data, FrameReading reading)
    {
        var function = reading.Function;
        if (data.Items is { } items)
        {
            if (items.Count == 0) return Make(reading, [], [], 0);
            if (items[0].Items is { } header) return Rows(reading, header, items.Skip(1).ToList());
            if (items[0].Fields is not null) return Objects(reading, items);
            throw Shaped($"{function}: expected an array of objects, or of arrays", "the items are neither objects nor arrays");
        }

        if (data.Fields is not { } fields)
            throw Shaped($"{function}: expected an array or an object, but was given {Blame.Shown(data.Value)}",
                "this is neither an array nor an object");

        if (fields.Count == 2
            && fields.FirstOrDefault(f => f.Name == "columns").Value?.Items is { } names
            && fields.FirstOrDefault(f => f.Name == "rows").Value?.Items is { } rows
            && names.All(n => n.Value is StringValue or KeywordValue)
            && rows.All(r => r.Items is not null))
            return Rows(reading, names, rows);

        return Columns(reading, fields);
    }

    private static FrameValue Objects(FrameReading reading, IReadOnlyList<FrameData> items)
    {
        var names = new List<string>();
        var cells = new Dictionary<string, FrameData?[]>(StringComparer.Ordinal);
        for (var row = 0; row < items.Count; row++)
        {
            var fields = items[row].Fields
                ?? throw Shaped($"{reading.Function}: row {row} is not an object, though the first is", $"row {row} is not an object");
            foreach (var (name, value) in fields)
            {
                if (!cells.TryGetValue(name, out var column))
                {
                    names.Add(name);
                    cells[name] = column = new FrameData?[items.Count];
                }

                if (column[row] is not null) throw Twice(reading, name);
                column[row] = value;
            }
        }

        // A map has no order of its own, so where the objects are maps their keys are sorted.
        if (items[0] is LispData) names.Sort(StringComparer.Ordinal);
        return Make(reading, names, [.. names.Select(n => cells[n])], items.Count);
    }

    private static FrameValue Rows(FrameReading reading, IReadOnlyList<FrameData> header, IReadOnlyList<FrameData> rows)
    {
        var names = header.Select(h => h.Value switch
        {
            StringValue text => text.Value,
            KeywordValue keyword => keyword.Name,
            var other => throw Shaped(
                $"{reading.Function}: a column name is a string, but the header has {Blame.Shown(other)}",
                "a name in the header is not a string")
        }).ToList();
        RequireDifferent(reading, names);

        var columns = names.Select(_ => new FrameData?[rows.Count]).ToArray();
        for (var row = 0; row < rows.Count; row++)
        {
            var cells = rows[row].Items
                ?? throw Shaped($"{reading.Function}: row {row} is not an array, though the header is", $"row {row} is not an array");
            if (cells.Count != names.Count)
                throw EvalException.About(
                    $"{reading.Function}: row {row} needs {Count(names.Count, "value")}, one per column, but it has {cells.Count}",
                    new CallFault(Spot.Arg(0), "Row of the wrong length", $"row {row} has {Count(cells.Count, "value")}")
                    {
                        Hint = cells.Count < names.Count
                            ? $"Give row {row} {Count(names.Count, "value")}, with null where there is none."
                            : $"Take the extra values out of row {row}, or add their names to the header."
                    });
            for (var i = 0; i < columns.Length; i++) columns[i][row] = cells[i];
        }

        return Make(reading, names, columns, rows.Count);
    }

    private static FrameValue Columns(FrameReading reading, IReadOnlyList<(string Name, FrameData Value)> fields)
    {
        var names = fields.Select(f => f.Name).ToList();
        RequireDifferent(reading, names);
        var columns = new FrameData?[fields.Count][];
        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = [.. fields[i].Value.Items
                ?? throw Shaped($"{reading.Function}: column :{names[i]} is not an array", $"column :{names[i]} is not an array")];
            if (columns[i].Length != columns[0].Length)
                throw EvalException.About(
                    $"{reading.Function}: column :{names[i]} needs {Count(columns[0].Length, "value")}, one per row like :{names[0]}, but it has {columns[i].Length}",
                    new CallFault(Spot.Arg(0), "Columns of different lengths", $"column :{names[i]} has {Count(columns[i].Length, "value")}")
                    {
                        Hint = columns[i].Length < columns[0].Length
                            ? $"Give :{names[i]} one value for each row, with null where there is none."
                            : $"Take the extra values out of :{names[i]}, or give :{names[0]} more."
                    });
        }

        return Make(reading, names, columns, columns.Length == 0 ? 0 : columns[0].Length);
    }

    private static FrameValue Make(FrameReading reading, IReadOnlyList<string> names, IReadOnlyList<FrameData?[]> columns,
        int height)
    {
        FrameText.RequireColumns(reading, names);
        return new FrameValue([.. names.Select((name, i) => reading.Types.ContainsKey(name)
            // A column whose type was asked for is read from the text of its cells.
            ? FrameText.Column(reading, name, [.. columns[i].Select(c => c is null || c.Value is NilValue ? null : c.Written)],
                row => $"row {row}")
            : FrameColumn.Of(name, [.. columns[i].Select(c => c?.Value ?? NilValue.Instance)]))], height);
    }

    private static void RequireDifferent(FrameReading reading, IReadOnlyList<string> names)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
            if (!taken.Add(name))
                throw Twice(reading, name);
    }

    private static EvalException Twice(FrameReading reading, string name) =>
        EvalException.About($"{reading.Function}: two columns are named :{name}",
            new CallFault(Spot.Arg(0), "Two columns of one name", $"there are two :{name} columns in this")
            {
                Hint = "Give each column its own name in the data."
            });

    private static EvalException Shaped(string message, string label) =>
        EvalException.About(message, new CallFault(Spot.Arg(0), "Wrong shape of data", label)
        {
            Hint = "Give an array of objects, an array of arrays whose first is the names, "
                + "{\"columns\": [...], \"rows\": [...]}, or an object with an array of values for each name."
        });

    private static string Count(int count, string word) => $"{count} {word}{(count == 1 ? "" : "s")}";

    public enum Shape { Records, Rows, Split, Columns }

    private static readonly JsonSerializerOptions Values = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Write(FrameValue frame, Stream output, Shape shape)
    {
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Encoder = Values.Encoder });
        switch (shape)
        {
            case Shape.Records:
                writer.WriteStartArray();
                for (var row = 0; row < frame.Height; row++)
                {
                    writer.WriteStartObject();
                    foreach (var column in frame.Columns)
                    {
                        writer.WritePropertyName(column.Name);
                        Cell(column[row]);
                    }

                    writer.WriteEndObject();
                    Drain();
                }

                writer.WriteEndArray();
                break;
            case Shape.Rows:
                writer.WriteStartArray();
                Names();
                Lines();
                writer.WriteEndArray();
                break;
            case Shape.Split:
                writer.WriteStartObject();
                writer.WritePropertyName("columns");
                Names();
                writer.WriteStartArray("rows");
                Lines();
                writer.WriteEndArray();
                writer.WriteEndObject();
                break;
            default:
                writer.WriteStartObject();
                foreach (var column in frame.Columns)
                {
                    writer.WriteStartArray(column.Name);
                    for (var row = 0; row < frame.Height; row++)
                    {
                        Cell(column[row]);
                        Drain();
                    }

                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
                break;
        }

        void Names()
        {
            writer.WriteStartArray();
            foreach (var column in frame.Columns) writer.WriteStringValue(column.Name);
            writer.WriteEndArray();
        }

        void Lines()
        {
            for (var row = 0; row < frame.Height; row++)
            {
                writer.WriteStartArray();
                foreach (var column in frame.Columns) Cell(column[row]);
                writer.WriteEndArray();
                Drain();
            }
        }

        void Drain()
        {
            if (writer.BytesPending > 1 << 16) writer.Flush();
        }

        void Cell(SExprBase value)
        {
            switch (value)
            {
                case NilValue: writer.WriteNullValue(); break;
                case StringValue text: writer.WriteStringValue(text.Value); break;
                case IntValue number: writer.WriteNumberValue(number.Value); break;
                // With a point where it is whole, so that it is read as a double again. JSON has no NaN or infinity.
                case DoubleValue number:
                    if (double.IsFinite(number.Value)) writer.WriteRawValue(FrameText.Write(number)!);
                    else writer.WriteNullValue();
                    break;
                default: JsonSerializer.Serialize(writer, value, value.GetType(), Values); break;
            }
        }
    }
}
