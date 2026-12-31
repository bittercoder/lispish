using System.Reflection;
using System.Text.RegularExpressions;

namespace Lispish;

// lispish.duck: SQL, Parquet and Arrow. DuckDB.NET and Apache.Arrow are not referenced: the program loads them with
// (package ...), and their types are found by name, so nothing else carries them. This file is what checks a call, and
// runs without them; what needs them is in Evaluator.DuckEngine.cs.
public sealed partial class Evaluator
{
    private const string DuckPackage = "(package \"DuckDB.NET.Data.Full\" \"2.0.1\")";

    private void DefineDuck()
    {
        DefineBuiltin("%duck-sql", args => DuckSql(args[0], ItemsOf(args[1])),
            signature: ["query", "arguments"], doc: "Runs a SQL query with DuckDB.");
        DefineBuiltin("%duck-read-parquet", args => ReadParquet(PathOfData("duck/read-parquet", args[0], 0)),
            signature: ["path"], doc: "A frame from a Parquet file.");
        DefineBuiltin("%duck-write-parquet",
            args => WriteParquet(DataToWrite("duck/write-parquet", args[0]), PathOfData("duck/write-parquet", args[1], 1)),
            signature: ["data", "path"], doc: "Writes a Parquet file.");
        DefineBuiltin("%duck-read-arrow", args => ReadArrow(PathOfData("duck/read-arrow", args[0], 0)),
            signature: ["path"], doc: "A frame from an Arrow file.");
        DefineBuiltin("%duck-write-arrow",
            args => WriteArrow(DataToWrite("duck/write-arrow", args[0]), PathOfData("duck/write-arrow", args[1], 1)),
            signature: ["data", "path"], doc: "Writes an Arrow file.");
        DefineScan("%duck-scan-parquet", "duck/scan-parquet", ScanParquet);
        DefineScan("%duck-scan-arrow", "duck/scan-arrow", ScanArrow);
    }

    private void DefineScan(string builtin, string function, Func<string, FrameSite, LazyFrameValue> scan) =>
        _core.Define(builtin, new BuiltinFunction(builtin, (args, _) =>
        {
            var site = t_site;
            t_site = default;
            return scan(PathOfData(function, args[0], 0), site);
        }) { Signature = new CallSignature(builtin, ["path"]), Doc = "A lazy plan that reads a file.", KnowsSite = true });

    private static string PathOfData(string function, SExprBase value, int argument) => value is StringValue { Value.Length: > 0 } text
        ? text.Value
        : throw About($"{function}: expected the path of a file as a string, but was given {Blame.Shown(value)}",
            Spot.Arg(argument), "Type mismatch",
            value is StringValue ? "this is empty" : $"this is {Blame.Describe(value)}",
            function.Contains("write")
                ? $"Give the data first, then the path, such as ({function} df \"sales{(function.EndsWith("arrow") ? ".arrow" : ".parquet")}\")."
                : $"Give the path as a string, such as \"sales{(function.EndsWith("arrow") ? ".arrow" : ".parquet")}\".");

    // A frame or a lazy plan, which are what can be written or given to a query.
    private static SExprBase DataToWrite(string function, SExprBase value) => value is FrameValue or LazyFrameValue
        ? value
        : throw About($"{function}: expected a frame or a lazy plan, but was given {Blame.Shown(value)}", Spot.Arg(0),
            value is GroupedFrameValue ? "Grouped frame" : "Expected a frame",
            value is GroupedFrameValue ? "this is a grouped frame" : $"this is {Blame.Describe(value)}",
            value is GroupedFrameValue
                ? GroupedHint
                : $"Give the data first, then the path, such as ({function} df \"sales{(function.EndsWith("arrow") ? ".arrow" : ".parquet")}\").");

    private sealed record DuckTable(string Name, SExprBase Data);

    // The query, the tables it can read and the values of its parameters, checked before DuckDB is needed.
    private FrameValue DuckSql(SExprBase query, System.Collections.Generic.List<SExprBase> rest)
    {
        const string function = "duck/sql";
        if (query is not StringValue { Value: var text })
            throw About($"{function}: expected the query as a string, but was given {Blame.Shown(query)}", Spot.Arg(0),
                "Type mismatch", $"this is {Blame.Describe(query)}",
                $"Give the SQL first, then the tables it reads, such as ({function} \"select * from sales\" {{\"sales\" sales}}).");
        if (SqlComments().Replace(text, "").Trim().Trim(';').Length == 0)
            throw About($"{function}: the query is empty", Spot.Arg(0), "Empty query", "there is no SQL in this",
                "Write a query, such as \"select 1\".");

        var tables = new System.Collections.Generic.List<DuckTable>();
        var next = 0;
        if (rest.Count > 0 && rest[0] is not KeywordValue)
        {
            next = 1;
            if (rest[0] is not MapValue map)
                throw About($"{function}: the tables are a map from names to frames, but were given {Blame.Shown(rest[0])}",
                    Spot.Arg(1), "Expected a map of tables", $"this is {Blame.Describe(rest[0])}",
                    "Name each table that the query reads, such as {\"sales\" sales}.");
            foreach (var (key, data) in map.Items.OrderBy(i => SpelledName(i.Key), StringComparer.Ordinal))
            {
                var name = key switch
                {
                    KeywordValue keyword => keyword.Name,
                    StringValue { Value.Length: > 0 } s => s.Value,
                    _ => throw About($"{function}: a table's name is a string or a keyword, but was given {Blame.Shown(key)}",
                        Spot.Arg(1), "Bad table name", $"{Blame.Shown(key)} is not a table name",
                        "Use a name such as \"sales\", as the query writes it.")
                };
                if (data is not (FrameValue or LazyFrameValue))
                    throw About($"{function}: table {name} is a frame or a lazy plan, but was given {Blame.Shown(data)}",
                        Spot.Arg(1), "Expected a frame", $"table {name} is {Blame.Describe(data)}",
                        data is GroupedFrameValue ? GroupedHint : "Make a frame of it with f/from, f/columns or f/read.");
                if (tables.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
                    throw About($"{function}: two tables are named {name}, as SQL ignores the case of names", Spot.Arg(1),
                        "Two tables of one name", $"{name} is named twice", "Give each table its own name.");
                tables.Add(new DuckTable(name, data));
            }
        }

        SExprBase? parameters = null;
        for (var i = next; i < rest.Count; i += 2)
        {
            if (rest[i] is not KeywordValue { Name: "params" })
                throw About($"{function}: the only option is :params, but was given {Blame.Shown(rest[i])}", Spot.Arg(1 + i),
                    "Unknown option", "this is not an option",
                    rest[i] is KeywordValue { Name: var written } && Suggest.DidYouMeanKeyword(written, ["params"]) is { } meant
                        ? meant
                        : "Give the values of the query's parameters as :params {:min 3}.");
            if (i + 1 == rest.Count)
                throw About($"{function}: :params has no value", Spot.Arg(1 + i), "Option without a value",
                    "no value follows this", "Give the values after it, such as :params {:min 3}.");
            parameters = rest[i + 1];
        }

        var values = ParametersOf(Code().Replace(text, " "), parameters);
        return RunSql(text, tables, values);
    }

    // The names and values of the parameters, as .NET values that DuckDB takes, checked against what the query reads. A
    // name of "" is a ? mark. The code is the query without its strings, quoted names and comments.
    private static IReadOnlyList<(string Name, object? Value)> ParametersOf(string code, SExprBase? written)
    {
        const string function = "duck/sql";
        var named = NamedMarks().Matches(code).Select(m => m.Groups[1].Value).Distinct().ToList();
        var numbered = NumberedMarks().Matches(code).Select(m => int.TryParse(m.Groups[1].Value, out var n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        var marks = Math.Max(code.Count(c => c == '?'), numbered);
        switch (written)
        {
            case null or NilValue when named.Count == 0 && marks == 0:
                return [];
            case null or NilValue:
                throw NoValues(named.Count > 0 ? named : null, marks, Spot.Arg(0));
            case MapValue map:
                if (map.Items.Keys.OrderBy(k => k.ToSyntax(), StringComparer.Ordinal)
                        .FirstOrDefault(k => k is not (KeywordValue or StringValue)) is { } bad)
                    throw About($"{function}: a parameter's name is a keyword or a string, but was given {Blame.Shown(bad)}",
                        Spot.Named("params"), "Bad parameter name", $"{Blame.Shown(bad)} is not a name",
                        "Use a keyword, such as :min for $min.");
                var given = map.Items.Select(i => SpelledName(i.Key)).ToHashSet();
                if (named.Where(n => !given.Contains(n)).ToList() is { Count: > 0 } missing)
                    throw NoValues(missing, 0, Spot.Named("params"));
                return
                [
                    .. map.Items.OrderBy(i => SpelledName(i.Key), StringComparer.Ordinal).Select(pair =>
                    {
                        var name = SpelledName(pair.Key)!;
                        if (!named.Contains(name))
                            throw About($"{function}: the query has no ${name} for the parameter :{name}", Spot.Named("params"),
                                "Unused parameter", $"the query never reads :{name}",
                                $"Write ${name} where the query needs the value, or take :{name} out of :params.");
                        return (name, ParameterValue(name, pair.Value));
                    })
                ];
            case VectorValue or List:
                var values = ItemsOf(written);
                if (named.Count > 0)
                    throw About($"{function}: the query reads ${named[0]} by name, but :params gives values in order",
                        Spot.Named("params"), "Missing query parameter", "these have no names",
                        $"Give them as a map, such as :params {{{string.Join(' ', named.Select(n => $":{n} 3"))}}}.");
                if (values.Count != marks)
                    throw About($"{function}: the query has {Suggest.Plural(marks, "mark")} for values, but :params has {values.Count}",
                        Spot.Named("params"), "Wrong number of parameters",
                        $"the query needs {Suggest.Plural(marks, "value")}",
                        "Give one value for each ? in the query, in order.");
                return [.. values.Select((value, i) => ("", ParameterValue((i + 1).ToString(), value)))];
            default:
                throw About($"{function}: :params is a map or a vector of values, but was given {Blame.Shown(written)}",
                    Spot.Named("params"), "Type mismatch", $"this is {Blame.Describe(written)}",
                    "Write :params {:min 3} for $min, or :params [3] for a ? mark.");
        }
    }

    private static EvalException NoValues(IReadOnlyList<string>? names, int marks, Spot at)
    {
        var (what, example) = names is null
            ? ($"the query has {Suggest.Plural(marks, "mark")} for values", $"[{string.Join(' ', Enumerable.Range(1, marks))}]")
            : ($"the query's {string.Join(", ", names.Select(n => "$" + n))} {(names.Count == 1 ? "has" : "have")} no value",
                "{" + string.Join(' ', names.Select(n => $":{n} 3")) + "}");
        return About($"duck/sql: {what}{(names is null ? ", but no :params" : "")}", at, "Missing query parameter",
            "this needs values", $"Give a value for each with :params, such as :params {example}.");
    }

    private static object? ParameterValue(string name, SExprBase value) => value switch
    {
        NilValue => null,
        IntValue number => number.Value,
        ByteValue number => (long)number.Value,
        BigIntValue number => number.Value,
        DoubleValue number => number.Value,
        FloatValue number => (double)number.Value,
        DecimalValue number => number.Value,
        StringValue text => text.Value,
        BooleanValue flag => flag.Value,
        DotNetObject { Value: DateTime or DateOnly or Guid } other => other.Value,
        _ => throw About($"duck/sql: parameter {name} is a number, string, bool, date or nil, but was given {Blame.Shown(value)}",
            Spot.Named("params"), "Unsupported parameter", $"parameter {name} is {Blame.Describe(value)}",
            value is VectorValue or List or SetValue
                ? "Give one value for each parameter, such as $low and $high for two."
                : "Make it a string first, with (str ...).")
    };

    [GeneratedRegex(@"--[^\n]*|/\*[\s\S]*?(\*/|$)")]
    private static partial Regex SqlComments();

    // What in a query is not code: strings, quoted names, dollar quoted strings and comments.
    [GeneratedRegex(@"'(''|[^'])*'|""(""""|[^""])*""|\$\$[\s\S]*?\$\$|--[^\n]*|/\*[\s\S]*?(\*/|$)")]
    private static partial Regex Code();

    [GeneratedRegex(@"\$([A-Za-z_][A-Za-z0-9_]*)")]
    private static partial Regex NamedMarks();

    [GeneratedRegex(@"\$([0-9]+)")]
    private static partial Regex NumberedMarks();

    // The assembly of a package that the program has loaded, or that a host refers to.
    private static Assembly PackageAssembly(string function, string name)
    {
        if (OperatingSystem.IsBrowser())
            throw new EvalException($"{function} is not available in the browser. Run this with lispish on your own machine",
                default);
        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
        if (loaded is not null) return loaded;
        try
        {
            return Assembly.Load(new AssemblyName(name));
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            // Said below, out of the catch.
        }

        throw About($"{function} needs the DuckDB package, which is not loaded", Spot.Call, "DuckDB is not loaded",
                "DuckDB is not loaded here",
                $"Add this line near the top of your program, before the call:\n\n    {DuckPackage}");
    }
}
