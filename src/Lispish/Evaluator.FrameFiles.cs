using System.Globalization;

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
    }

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
