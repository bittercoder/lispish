using System.Globalization;
using System.Text;

namespace Lispish;

// Reading and writing data frames as text and as files (see Frames/).
public sealed partial class Evaluator
{
    private void DefineFrameFiles()
    {
        DefineBuiltin("%frame-parse-csv", args =>
        {
            const string function = "f/parse-csv";
            var options = FrameOptions.Read(function, args[1], 1, "separator", "types", "infer", "max-record",
                "short-rows", "long-rows");
            using var text = new StringReader(TextToParse(function, args[0]));
            return FrameCsv.Parse(text, options.Separator(','), options.Reading(function));
        },
            signature: ["text", "options"], doc: "A frame from separated values.");
        DefineBuiltin("%frame-to-csv", args =>
        {
            const string function = "f/to-csv";
            var frame = AsFrame(function, args[0]);
            var options = FrameOptions.Read(function, args[1], 1, "separator");
            var text = new StringWriter(CultureInfo.InvariantCulture);
            FrameCsv.Write(frame, text, options.Separator(','));
            return new StringValue(text.ToString());
        },
            signature: ["frame", "options"], doc: "A frame as separated values.");
        DefineBuiltin("%frame-parse-markdown", args =>
        {
            const string function = "f/parse-markdown";
            var options = FrameOptions.Read(function, args[1], 1, "table", "types", "infer");
            return FrameMarkdown.Parse(TextToParse(function, args[0]), options.Table(), options.Reading(function));
        },
            signature: ["text", "options"], doc: "A frame from a Markdown table.");
        DefineBuiltin("%frame-to-markdown", args =>
        {
            var frame = AsFrame("f/to-markdown", args[0]);
            var text = new StringWriter(CultureInfo.InvariantCulture);
            FrameMarkdown.Write(frame, text);
            return new StringValue(text.ToString());
        },
            signature: ["frame"], doc: "A frame as a Markdown table.");
        DefineBuiltin("%frame-parse-html", args =>
        {
            const string function = "f/parse-html";
            var options = FrameOptions.Read(function, args[1], 1, "table", "types", "infer");
            return FrameHtml.Parse(TextToParse(function, args[0]), options.Get("table") ?? Numbers.Int(0),
                options.Reading(function));
        },
            signature: ["text", "options"], doc: "A frame from a table in HTML.");
        DefineBuiltin("%frame-to-html", args =>
        {
            var frame = AsFrame("f/to-html", args[0]);
            var text = new StringWriter(CultureInfo.InvariantCulture);
            FrameHtml.Write(frame, text);
            return new StringValue(text.ToString());
        },
            signature: ["frame"], doc: "A frame as an HTML table.");
        DefineBuiltin("%frame-parse-json", args =>
        {
            const string function = "f/parse-json";
            var reading = FrameOptions.Read(function, args[1], 1, "types").Reading(function);
            return args[0] switch
            {
                StringValue text => FrameJson.Parse(text.Value, reading),
                FrameValue frame => frame,
                var data => FrameJson.From(new LispData(data, DataFields, DataItems), reading)
            };
        },
            signature: ["source", "options"], doc: "A frame from JSON or data of its shapes.");
        DefineBuiltin("%frame-to-json", args =>
        {
            const string function = "f/to-json";
            var frame = AsFrame(function, args[0]);
            var shape = FrameOptions.Read(function, args[1], 1, "shape").Shape();
            using var bytes = new MemoryStream();
            WriteJson(function, frame, bytes, shape);
            return new StringValue(Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length));
        },
            signature: ["frame", "options"], doc: "A frame as JSON.");
        DefineBuiltin("%frame-read",
            args => ReadFrame("f/read", PathOf("f/read", args[0], 0), args[1]),
            signature: ["path", "options"], doc: "A frame from a file.");
        DefineBuiltin("%frame-write", args =>
        {
            WriteFrame(AsFrame("f/write", args[0]), PathOf("f/write", args[1], 1), args[2]);
            return NilValue.Instance;
        },
            signature: ["frame", "path", "options"], doc: "Writes a frame to a file.");
    }

    private static readonly string[] FrameFormats = ["csv", "tsv", "markdown", "html", "json"];

    // The media types that :format takes, beside any that ends +json.
    private static readonly Dictionary<string, string> MediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["text/csv"] = "csv",
        ["text/tab-separated-values"] = "tsv",
        ["text/markdown"] = "markdown",
        ["text/html"] = "html",
        ["application/json"] = "json"
    };

    // The format that a media type such as "text/csv; charset=utf-8" names. Of its parameters only a charset matters, as
    // files are UTF-8.
    private static string MediaType(string function, string written, int argument)
    {
        var parts = written.Split(';', StringSplitOptions.TrimEntries);
        var type = parts[0];
        var slash = type.IndexOf('/');
        var format = MediaTypes.GetValueOrDefault(type)
            ?? (slash > 0 && type.Length > slash + "/+json".Length
                             && type.EndsWith("+json", StringComparison.OrdinalIgnoreCase) ? "json" : null)
            ?? throw UnknownFormat(function, new StringValue(written), argument);
        foreach (var parameter in parts.Skip(1))
        {
            var equals = parameter.IndexOf('=');
            if (equals < 0 || !parameter[..equals].Trim().Equals("charset", StringComparison.OrdinalIgnoreCase)) continue;
            var charset = parameter[(equals + 1)..].Trim().Trim('"');
            if (charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
                || charset.Equals("utf8", StringComparison.OrdinalIgnoreCase)) continue;
            var done = function is "f/read" or "f/scan" ? "read" : "written";
            var instead = done == "read"
                ? "Save the file as UTF-8, and leave the charset out or give charset=utf-8."
                : "Leave the charset out, or give charset=utf-8.";
            throw About($"{function}: files are {done} as UTF-8, but the media type says charset={charset}",
                Spot.Arg(argument), "Charset that is not UTF-8", $"charset={charset} is not UTF-8", instead);
        }

        return format;
    }

    private static EvalException UnknownFormat(string function, SExprBase given, int argument)
    {
        var list = string.Join(" ", FrameFormats.Select(f => ":" + f));
        var near = Suggest.DidYouMeanKeyword(
            given is StringValue text ? text.Value.TrimStart(':', '.') : SpelledName(given), FrameFormats);
        return About(
            $"{function}: :format is one of {list} or a media type such as \"text/csv\", but was given {Blame.Shown(given)}",
            Spot.Arg(argument), "Unknown format", "this is not a format",
            near ?? $"Give one of {list}, or {Suggest.Join([.. MediaTypes.Keys.Select(t => $"\"{t}\""), "a type ending +json"], "or")}.");
    }

    // What a file is, from :format or else the end of its name. The options begin at the argument after the path.
    private static string FrameFormat(string function, string path, SExprBase written, int pathArgument)
    {
        var items = ItemsOf(written);
        var list = string.Join(" ", FrameFormats.Select(f => ":" + f));
        for (var i = 0; i + 1 < items.Count; i += 2)
            if (items[i] is KeywordValue { Name: "format" })
            {
                var argument = pathArgument + 1 + i + 1;
                return items[i + 1] switch
                {
                    KeywordValue { Name: var given } when FrameFormats.Contains(given) => given,
                    StringValue { Value: var type } when type.Contains('/') => MediaType(function, type, argument),
                    var other => throw UnknownFormat(function, other, argument)
                };
            }

        if (path.Length == 0) throw CannotUse(function, pathArgument == 0 ? "read" : "write", path, pathArgument, new IOException());
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".csv" => "csv",
            ".tsv" or ".tab" => "tsv",
            ".md" or ".markdown" => "markdown",
            ".html" or ".htm" => "html",
            ".json" => "json",
            ".parquet" => throw ThroughDuck(function, path, pathArgument, "parquet", "Parquet"),
            ".arrow" or ".feather" or ".arrows" => throw ThroughDuck(function, path, pathArgument, "arrow", "Arrow"),
            _ => throw About($"{function}: cannot tell the format from the name {Path.GetFileName(path)}", Spot.Arg(pathArgument),
                "Unknown format", "this name does not say what format it is",
                $"Add :format after the path, such as :format :csv or a media type such as :format \"text/csv\". The formats are {list}.")
        };
    }

    // Parquet and Arrow need packages, so it is lispish.duck that reads and writes them.
    private static EvalException ThroughDuck(string function, string path, int argument, string format, string name)
    {
        var instead = function switch
        {
            "f/read" => $"(duck/read-{format} path)",
            "f/scan" => $"(duck/scan-{format} path)",
            _ => $"(duck/write-{format} data path)"
        };
        return About($"{function}: {name} files are {(argument == 0 ? "read" : "written")} by lispish.duck, not {function}",
            Spot.Arg(argument), $"{name} file", $"this is {(name == "Arrow" ? "an Arrow" : "a Parquet")} file",
            $"Use {instead}, after {DuckPackage} and (require lispish.duck :as duck).");
    }

    // What f/read and f/scan are told of a file: its format and options, checked, and that it is there.
    private static (string Format, FrameOptions Options, FrameReading Reading, string Full) FileToRead(
        string function, string path, SExprBase written, string? full = null)
    {
        var format = FrameFormat(function, path, written, 0);
        var options = FrameOptions.Read(function, written, 1, format switch
        {
            "csv" or "tsv" => ["format", "separator", "types", "infer", "max-record", "short-rows", "long-rows"],
            "markdown" or "html" => ["format", "table", "types", "infer"],
            _ => ["format", "types"]
        });
        var reading = options.Reading(function);
        full ??= Path.GetFullPath(path);
        if (!File.Exists(full) && !Directory.Exists(full)) throw NoFile(function, path);
        return (format, options, reading, full);
    }

    // What a failure to open or to read a file is said as.
    internal static T Reading<T>(string function, string path, string full, Func<string, T> read)
    {
        Exception failure;
        try
        {
            return read(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failure = e;
        }

        throw CannotUse(function, "read", path, 0, failure);
    }

    // Separated values are read a record at a time, and the others whole. A relative path is from the current folder.
    // Only the columns that are wanted are made, where the format lets the others be passed over. A plan gives the full
    // path of the file as it was when the scan was written, and the messages name it as the program did.
    private static FrameValue ReadFrame(string function, string path, SExprBase written, IReadOnlySet<string>? wanted = null,
        string? full = null)
    {
        var (format, options, reading, file) = FileToRead(function, path, written, full);
        return Reading(function, path, file, _ =>
        {
            switch (format)
            {
                case "csv" or "tsv":
                    using (var input = new StreamReader(file))
                        return FrameCsv.Parse(input, options.Separator(format == "tsv" ? '\t' : ','), reading, wanted);
                case "markdown":
                    return FrameMarkdown.Parse(File.ReadAllText(file), options.Table(), reading);
                case "html":
                    return FrameHtml.Parse(File.ReadAllText(file), options.Get("table") ?? Numbers.Int(0), reading);
                default:
                    return FrameJson.Parse(File.ReadAllText(file), reading);
            }
        });
    }

    private static EvalException NoFile(string function, string path)
    {
        var folder = Path.GetDirectoryName(path);
        var name = Path.GetFileName(path);
        var near = Directory.Exists(Path.GetFullPath(string.IsNullOrEmpty(folder) ? "." : folder))
            ? Suggest.Similar(name, Directory.EnumerateFiles(Path.GetFullPath(string.IsNullOrEmpty(folder) ? "." : folder))
                .Select(f => Path.GetFileName(f)!))
            : [];
        return About($"{function}: there is no file {path}", Spot.Arg(0), "File not found", "there is no such file",
            near.Count > 0
                ? $"Did you mean {Suggest.Join([.. near.Select(n => $"\"{Path.Combine(folder ?? "", n)}\"")], "or")}?"
                : "Check the path. A relative path is looked for in the current folder.");
    }

    // .NET's own words have the full path, so say what can be told without them.
    private static EvalException CannotUse(string function, string verb, string path, int argument, Exception cause)
    {
        var folder = Path.GetDirectoryName(path);
        var (why, label, hint) =
            path.Length == 0 ? ("the path is empty", "this is empty", "Give the name of a file, such as \"sales.csv\".")
            : Directory.Exists(path) ? ($"{path} is a folder, not a file", "this is a folder", "Add the name of a file to it.")
            : folder is { Length: > 0 } && !Directory.Exists(folder)
                ? ($"there is no folder {folder}", "its folder does not exist", $"Make the folder {folder} first, or give another path.")
                : ($"{path} could not be opened", "this file could not be opened",
                    "Check that you may use the file and that no other program has it open.");
        return EvalException.About($"{function} cannot {verb} the file: {why}",
            new CallFault(Spot.Arg(argument), "Cannot use the file", label) { Hint = hint }, cause);
    }

    private static void WriteFrame(FrameValue frame, string path, SExprBase written)
    {
        const string function = "f/write";
        var format = FrameFormat(function, path, written, 1);
        var options = FrameOptions.Read(function, written, 2, format switch
        {
            "csv" or "tsv" => ["format", "separator"],
            "json" => ["format", "shape"],
            _ => ["format"]
        });
        // What can be wrong with the options is said before the file is touched.
        var separator = options.Separator(format == "tsv" ? '\t' : ',');
        var shape = options.Shape();
        Exception? failure = null;
        try
        {
            if (format == "json")
            {
                // Made before the file is opened, so that a frame that cannot be written leaves what was there.
                using var bytes = new MemoryStream();
                WriteJson(function, frame, bytes, shape);
                using var stream = File.Create(path);
                bytes.WriteTo(stream);
                return;
            }

            using var output = new StreamWriter(path);
            if (format == "markdown") FrameMarkdown.Write(frame, output);
            else if (format == "html") FrameHtml.Write(frame, output);
            else FrameCsv.Write(frame, output, separator);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            failure = e;
        }

        if (failure is not null) throw CannotUse(function, "write", path, 1, failure);
    }

    private static void WriteJson(string function, FrameValue frame, Stream output, FrameJson.Shape shape)
    {
        Exception failure;
        try
        {
            FrameJson.Write(frame, output, shape);
            return;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException
                                      or System.Text.Json.JsonException)
        {
            failure = e;
        }

        throw EvalException.About($"{function}: a value in the frame cannot be written as JSON",
            new CallFault(Spot.Arg(0), "Cannot write as JSON", "a value in this has no JSON form")
            {
                Hint = "Drop the column that holds it, with f/drop, or make it a string with f/with."
            }, failure);
    }

    // The names and values of a map, a record or a dictionary, as f/from takes them.
    private static IReadOnlyList<(string, SExprBase)>? DataFields(SExprBase value) =>
        value is MapValue or RecordValue
            or DotNetObject { Value: System.Collections.IDictionary or IEnumerable<KeyValuePair<string, object?>> }
            ? [.. FieldsOf("f/parse-json", value, Spot.Arg(0))!.Value.Fields]
            : null;

    private static IReadOnlyList<SExprBase>? DataItems(SExprBase value) =>
        value is not (StringValue or MapValue) && DataFields(value) is null
        && (value is DotNetObject { Value: System.Collections.IEnumerable and not string } || Sequences.IsSequence(value))
            ? ItemsOf(value)
            : null;

    private static string TextToParse(string function, SExprBase value) => value is StringValue text
        ? text.Value
        : throw About($"{function}: expected the text as a string, but was given {Blame.Shown(value)}", Spot.Arg(0),
            "Type mismatch", $"this is {Blame.Describe(value)}",
            value is FrameValue
                ? "This is already a frame, so there is nothing to parse."
                : "Give the text as a string. To read a file, use f/read.");

    private static string PathOf(string function, SExprBase value, int argument) => value is StringValue text
        ? text.Value
        : throw About($"{function}: expected the path of a file as a string, but was given {Blame.Shown(value)}",
            Spot.Arg(argument), "Type mismatch", $"this is {Blame.Describe(value)}",
            function == "f/write"
                ? "Give the frame first, then the path, such as (f/write df \"sales.csv\")."
                : "Give the path as a string, such as \"sales.csv\".");

    // The options that a parser or a writer was given, in pairs.
    private sealed class FrameOptions
    {
        private readonly string _function;
        private readonly Dictionary<string, (SExprBase Value, int Argument)> _given;

        private FrameOptions(string function, Dictionary<string, (SExprBase, int)> given) =>
            (_function, _given) = (function, given);

        // The first of the options is the argument at the given place.
        public static FrameOptions Read(string function, SExprBase written, int first, params string[] allowed) =>
            new(function, Options(function, written, first, allowed));

        public SExprBase? Get(string name) => _given.TryGetValue(name, out var found) ? found.Value : null;

        private EvalException Bad(string option, string message, string title, string label, string hint) =>
            About($"{_function}: {message}", Spot.Arg(_given[option].Argument), title, label, hint);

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
                ? throw Bad("separator",
                    $":separator is one character, not a quote or a line end, but was given {Blame.Shown(given!)}",
                    "Bad separator", "this cannot separate fields", "Give one character, such as \";\" or \"\\t\".")
                : separator;
        }

        // A number of rows or characters, above 0.
        public int Count(string name, int otherwise) => Get(name) switch
        {
            null => otherwise,
            IntValue { Value: > 0 and <= int.MaxValue } number => (int)number.Value,
            var other => throw Bad(name, $":{name} is a whole number above 0, but was given {Blame.Shown(other)}",
                $"Bad {name}", other is IntValue ? "this is less than 1" : $"this is {Blame.Describe(other)}",
                $"Give a whole number, such as :{name} {otherwise}.")
        };

        public int Table() => Get("table") switch
        {
            null => 0,
            IntValue { Value: >= 0 and <= int.MaxValue } number => (int)number.Value,
            var other => throw Bad("table", $":table is the number of a table, counting from 0, but was given {Blame.Shown(other)}",
                "Bad table number", $"this is {Blame.Describe(other)}", "Give :table 0 for the first table.")
        };

        public FrameJson.Shape Shape()
        {
            var given = Get("shape");
            string[] shapes = ["records", "rows", "split", "columns"];
            return given switch
            {
                null => FrameJson.Shape.Records,
                KeywordValue { Name: "records" } => FrameJson.Shape.Records,
                KeywordValue { Name: "rows" } => FrameJson.Shape.Rows,
                KeywordValue { Name: "split" } => FrameJson.Shape.Split,
                KeywordValue { Name: "columns" } => FrameJson.Shape.Columns,
                _ => throw Bad("shape", $":shape is one of :records :rows :split :columns, but was given {Blame.Shown(given)}",
                    "Unknown shape", "this is not a shape of JSON",
                    Suggest.DidYouMeanKeyword(SpelledName(given), shapes) ?? "Use :records, :rows, :split or :columns.")
            };
        }

        public FrameReading Reading(string function)
        {
            var infer = Get("infer") switch
            {
                null => true,
                BooleanValue flag => flag.Value,
                var other => throw Bad("infer", $":infer is true or false, but was given {Blame.Shown(other)}",
                    "Type mismatch", $"this is {Blame.Describe(other)}", "Give :infer true or :infer false.")
            };
            var types = new Dictionary<string, FrameType>(StringComparer.Ordinal);
            if (Get("types") is { } given)
            {
                if (given is not MapValue map)
                    throw Bad("types", $":types is a map of column names to types, but was given {Blame.Shown(given)}",
                        "Type mismatch", $"this is {Blame.Describe(given)}", "Write a map, such as :types {:qty :int}.");
                foreach (var (key, type) in map.Items)
                {
                    var name = ColumnName(function, key, Spot.Named("types"));
                    types[name] = type is KeywordValue keyword
                        && Enum.TryParse<FrameType>(keyword.Name, ignoreCase: true, out var found)
                        && found != FrameType.Any && keyword.Name == found.Name()
                            ? found
                            : throw BadType(function, name, type);
                }
            }

            return new FrameReading(function, types, infer)
            {
                LongestRecord = Count("max-record", CsvReader.DefaultLongestRecord),
                ShortRows = Rows("short-rows", "short", RaggedRows.Fill,
                    "A short row has nothing to cut off. Use :fill to read the missing values as nil, or :skip to leave the row out."),
                LongRows = Rows("long-rows", "long", RaggedRows.Truncate,
                    "A long row has nothing to fill. Use :truncate to drop the extra values, or :skip to leave the row out.")
            };
        }

        // What to do with rows of one side: :error, :skip, or what mends a row of that side.
        private RaggedRows Rows(string option, string side, RaggedRows mend, string otherSide)
        {
            var given = Get(option);
            if (given is null) return RaggedRows.Error;
            var name = (given as KeywordValue)?.Name;
            var repair = mend.ToString().ToLowerInvariant();
            if (name == "error") return RaggedRows.Error;
            if (name == "skip") return RaggedRows.Skip;
            if (name == repair) return mend;
            var other = side == "short" ? "truncate" : "fill";
            string[] ways = ["error", repair, "skip"];
            var near = name == other ? [] : Suggest.Similar(SpelledName(given) ?? "", ways);
            var function = _function;
            throw EvalException.About(
                $"{function}: :{option} is one of :error :{repair} :skip, but was given {Blame.Shown(given)}",
                new CallFault(Spot.Arg(_given[option].Argument), $"Unknown way to read {side} rows",
                    $"this is not a way to read {side} rows")
                {
                    Hint = name == other ? otherSide
                        : Suggest.DidYouMeanKeyword(SpelledName(given), ways) ?? $"Use :error, :{repair} or :skip.",
                    Fixes = call =>
                        [.. near.Select(way => FixEdits.Option(call, function, option, way, "Read the rows"))
                            .OfType<Fix>()
                            .Select(fix => near.Count == 1 ? fix with { Confidence = Confidence.Likely } : fix)]
                });
        }

        private static EvalException BadType(string function, string column, SExprBase type)
        {
            string[] types = ["int", "double", "decimal", "string", "bool", "date"];
            var meant = SpelledName(type)?.ToLowerInvariant() switch
            {
                "integer" or "long" => "int",
                "str" or "text" => "string",
                "float" or "number" => "double",
                "boolean" => "bool",
                "datetime" => "date",
                var name => name
            };
            return About($"{function}: a type is one of :int :double :decimal :string :bool :date, but was given {Blame.Shown(type)}",
                Spot.Named("types", column), "Unknown type", "this is not a type",
                Suggest.DidYouMeanKeyword(meant, types) ?? "Use :int, :double, :decimal, :string, :bool or :date.");
        }
    }
}
