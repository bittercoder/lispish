using System.Globalization;
using System.Text;

namespace Lispish;

// Reading and writing data frames as text and as files (see Frames/).
public sealed partial class Evaluator
{
    private void DefineFrameFiles()
    {
        void Define(string name, int count, string signature, string doc, Func<IReadOnlyList<SExprBase>, SExprBase> body) =>
            DefineBuiltin(name, args => args.Count == count
                ? body(args)
                : throw new EvalException($"{name} takes {signature}", default), signature: signature, doc: doc);

        Define("%frame-parse-csv", 2, "text options", "A frame from separated values.", args =>
        {
            const string function = "f/parse-csv";
            var options = FrameOptions.Read(function, args[1], "separator", "types", "infer");
            using var text = new StringReader(TextOf(function, args[0]));
            return FrameCsv.Parse(text, options.Separator(','), options.Reading(function));
        });
        Define("%frame-to-csv", 2, "frame options", "A frame as separated values.", args =>
        {
            const string function = "f/to-csv";
            var frame = AsFrame(function, args[0]);
            var options = FrameOptions.Read(function, args[1], "separator");
            var text = new StringWriter(CultureInfo.InvariantCulture);
            FrameCsv.Write(frame, text, options.Separator(','));
            return new StringValue(text.ToString());
        });
        Define("%frame-parse-markdown", 2, "text options", "A frame from a Markdown table.", args =>
        {
            const string function = "f/parse-markdown";
            var options = FrameOptions.Read(function, args[1], "table", "types", "infer");
            return FrameMarkdown.Parse(TextOf(function, args[0]), options.Table(), options.Reading(function));
        });
        Define("%frame-to-markdown", 1, "frame", "A frame as a Markdown table.", args =>
        {
            var frame = AsFrame("f/to-markdown", args[0]);
            var text = new StringWriter(CultureInfo.InvariantCulture);
            FrameMarkdown.Write(frame, text);
            return new StringValue(text.ToString());
        });
        Define("%frame-parse-html", 2, "text options", "A frame from a table in HTML.", args =>
        {
            const string function = "f/parse-html";
            var options = FrameOptions.Read(function, args[1], "table", "types", "infer");
            return FrameHtml.Parse(TextOf(function, args[0]), options.Get("table") ?? Numbers.Int(0),
                options.Reading(function));
        });
        Define("%frame-to-html", 1, "frame", "A frame as an HTML table.", args =>
        {
            var frame = AsFrame("f/to-html", args[0]);
            var text = new StringWriter(CultureInfo.InvariantCulture);
            FrameHtml.Write(frame, text);
            return new StringValue(text.ToString());
        });
        Define("%frame-parse-json", 2, "source options", "A frame from JSON or data of its shapes.", args =>
        {
            const string function = "f/parse-json";
            var reading = FrameOptions.Read(function, args[1], "types").Reading(function);
            return args[0] switch
            {
                StringValue text => FrameJson.Parse(text.Value, reading),
                FrameValue frame => frame,
                var data => FrameJson.From(new LispData(data, DataFields, DataItems), reading)
            };
        });
        Define("%frame-to-json", 2, "frame options", "A frame as JSON.", args =>
        {
            const string function = "f/to-json";
            var frame = AsFrame(function, args[0]);
            var shape = FrameOptions.Read(function, args[1], "shape").Shape();
            using var bytes = new MemoryStream();
            WriteJson(function, frame, bytes, shape);
            return new StringValue(Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length));
        });
        Define("%frame-read", 2, "path options", "A frame from a file.",
            args => ReadFrame(TextOf("f/read", args[0]), args[1]));
        Define("%frame-write", 3, "frame path options", "Writes a frame to a file.", args =>
        {
            WriteFrame(AsFrame("f/write", args[0]), TextOf("f/write", args[1]), args[2]);
            return NilValue.Instance;
        });
    }

    private static readonly string[] FrameFormats = ["csv", "tsv", "markdown", "html", "json"];

    // What a file is, from :format or else the end of its name.
    private static string FrameFormat(string function, string path, SExprBase written)
    {
        var options = ItemsOf(written, () => $"{function}: options are given in pairs");
        for (var i = 0; i + 1 < options.Count; i += 2)
            if (options[i] is KeywordValue { Name: "format" })
                return options[i + 1] is KeywordValue { Name: var given } && FrameFormats.Contains(given)
                    ? given
                    : throw new EvalException(
                        $"{function}: :format is one of {string.Join(" ", FrameFormats.Select(f => ":" + f))}, got {options[i + 1].ToSyntax()}",
                        default);

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".csv" => "csv",
            ".tsv" or ".tab" => "tsv",
            ".md" or ".markdown" => "markdown",
            ".html" or ".htm" => "html",
            ".json" => "json",
            _ => throw new EvalException(
                $"{function}: cannot tell the format from {Path.GetFileName(path)}; give :format, one of {string.Join(" ", FrameFormats.Select(f => ":" + f))}",
                default)
        };
    }

    // Separated values are read a record at a time, and the others whole. A relative path is from the current folder.
    private static FrameValue ReadFrame(string path, SExprBase written)
    {
        const string function = "f/read";
        var format = FrameFormat(function, path, written);
        var options = FrameOptions.Read(function, written, format switch
        {
            "csv" or "tsv" => ["format", "separator", "types", "infer"],
            "markdown" or "html" => ["format", "table", "types", "infer"],
            _ => ["format", "types"]
        });
        var reading = options.Reading(function);
        var full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new EvalException($"{function}: file not found: {full}", default);
        try
        {
            switch (format)
            {
                case "csv" or "tsv":
                    using (var input = new StreamReader(full))
                        return FrameCsv.Parse(input, options.Separator(format == "tsv" ? '\t' : ','), reading);
                case "markdown":
                    return FrameMarkdown.Parse(File.ReadAllText(full), options.Table(), reading);
                case "html":
                    return FrameHtml.Parse(File.ReadAllText(full), options.Get("table") ?? Numbers.Int(0), reading);
                default:
                    return FrameJson.Parse(File.ReadAllText(full), reading);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new EvalException($"{function}: {e.Message}", default, e);
        }
    }

    private static void WriteFrame(FrameValue frame, string path, SExprBase written)
    {
        const string function = "f/write";
        var format = FrameFormat(function, path, written);
        var options = FrameOptions.Read(function, written, format switch
        {
            "csv" or "tsv" => ["format", "separator"],
            "json" => ["format", "shape"],
            _ => ["format"]
        });
        // What can be wrong with the options is said before the file is touched.
        var separator = options.Separator(format == "tsv" ? '\t' : ',');
        var shape = options.Shape();
        try
        {
            if (format == "json")
            {
                using var stream = File.Create(path);
                WriteJson(function, frame, stream, shape);
                return;
            }

            using var output = new StreamWriter(path);
            if (format == "markdown") FrameMarkdown.Write(frame, output);
            else if (format == "html") FrameHtml.Write(frame, output);
            else FrameCsv.Write(frame, output, separator);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new EvalException($"{function}: {e.Message}", default, e);
        }
    }

    private static void WriteJson(string function, FrameValue frame, Stream output, FrameJson.Shape shape)
    {
        try
        {
            FrameJson.Write(frame, output, shape);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException
                                      or System.Text.Json.JsonException)
        {
            throw new EvalException($"{function}: {e.Message}", default, e);
        }
    }

    // The names and values of a map, a record or a dictionary, as f/from takes them.
    private static IReadOnlyList<(string, SExprBase)>? DataFields(SExprBase value) =>
        value is MapValue or RecordValue
            or DotNetObject { Value: System.Collections.IDictionary or IEnumerable<KeyValuePair<string, object?>> }
            ? [.. FieldsOf("f/parse-json", value).Fields]
            : null;

    private static IReadOnlyList<SExprBase>? DataItems(SExprBase value) =>
        value is not (StringValue or MapValue) && DataFields(value) is null
        && (value is DotNetObject { Value: System.Collections.IEnumerable and not string } || Sequences.IsSequence(value))
            ? ItemsOf(value, () => "f/parse-json: expected a sequence")
            : null;

    private static string TextOf(string function, SExprBase value) => value is StringValue text
        ? text.Value
        : throw new EvalException($"{function}: expected a string, got {value.ToSyntax()}", default);

    // The options that a parser or a writer was given, in pairs.
    private sealed class FrameOptions
    {
        private readonly string _function;
        private readonly Dictionary<string, SExprBase> _given = new(StringComparer.Ordinal);

        private FrameOptions(string function) => _function = function;

        public static FrameOptions Read(string function, SExprBase written, params string[] allowed)
        {
            var items = ItemsOf(written, () => $"{function}: options are given in pairs");
            if (items.Count % 2 != 0) throw new EvalException($"{function}: options are given in pairs", default);
            var options = new FrameOptions(function);
            for (var i = 0; i < items.Count; i += 2)
            {
                if (items[i] is not KeywordValue { Name: var name } || !allowed.Contains(name))
                    throw new EvalException(
                        $"{function}: the options are {string.Join(" ", allowed.Select(a => ":" + a))}, got {items[i].ToSyntax()}",
                        default);
                options._given[name] = items[i + 1];
            }

            return options;
        }

        public SExprBase? Get(string name) => _given.GetValueOrDefault(name);

        public char Separator(char otherwise)
        {
            var given = Get("separator");
            var separator = given switch
            {
                null => otherwise,
                StringValue { Value.Length: 1 } text => text.Value[0],
                CharacterValue { Value.IsBmp: true } character => (char)character.Value.Value,
                _ => '"'
            };
            return separator is '"' or '\r' or '\n'
                ? throw new EvalException(
                    $"{_function}: :separator is one character, not a quote or a line end, got {given!.ToSyntax()}", default)
                : separator;
        }

        public int Table() => Get("table") switch
        {
            null => 0,
            IntValue { Value: >= 0 and <= int.MaxValue } number => (int)number.Value,
            var other => throw new EvalException(
                $"{_function}: :table is the number of a table, counting from 0, got {other.ToSyntax()}", default)
        };

        public FrameJson.Shape Shape() => Get("shape") switch
        {
            null => FrameJson.Shape.Records,
            KeywordValue { Name: "records" } => FrameJson.Shape.Records,
            KeywordValue { Name: "rows" } => FrameJson.Shape.Rows,
            KeywordValue { Name: "split" } => FrameJson.Shape.Split,
            KeywordValue { Name: "columns" } => FrameJson.Shape.Columns,
            var other => throw new EvalException(
                $"{_function}: :shape is one of :records :rows :split :columns, got {other.ToSyntax()}", default)
        };

        public FrameReading Reading(string function)
        {
            var infer = Get("infer") switch
            {
                null => true,
                BooleanValue flag => flag.Value,
                var other => throw new EvalException($"{function}: :infer is true or false, got {other.ToSyntax()}", default)
            };
            var types = new Dictionary<string, FrameType>(StringComparer.Ordinal);
            if (Get("types") is { } given)
            {
                if (given is not MapValue map)
                    throw new EvalException($"{function}: :types is a map of column names to types, got {given.ToSyntax()}", default);
                foreach (var (name, type) in map.Items)
                    types[ColumnName(function, name)] = type is KeywordValue keyword
                        && Enum.TryParse<FrameType>(keyword.Name, ignoreCase: true, out var found)
                        && found != FrameType.Any && keyword.Name == TypeName(found)
                            ? found
                            : throw new EvalException(
                                $"{function}: a type is one of :int :double :decimal :string :bool :date, got {type.ToSyntax()}",
                                default);
            }

            return new FrameReading(function, types, infer);
        }
    }
}
