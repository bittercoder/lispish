using System.Collections.Immutable;
using System.Data.Common;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Lispish;

// What lispish.duck does with DuckDB and Apache.Arrow, once they are loaded (see Evaluator.Duck.cs). DuckDB is used
// through System.Data.Common, which it implements, and frames go to it as Arrow record batches. Each call has a database
// of its own, in memory.
public sealed partial class Evaluator
{
    private const int WriteBatch = 100_000;

    // ---- opening

    private DbConnection Connect(string function)
    {
        var assembly = PackageAssembly(function, "DuckDB.NET.Data");
        var type = assembly.GetType("DuckDB.NET.Data.DuckDBConnection", throwOnError: true)!;
        if (assembly.GetName().Version is { Major: < 2 } old)
            throw About($"{function} needs DuckDB.NET 2.0 or later, but {old.ToString(3)} is loaded", Spot.Call,
                "DuckDB is too old", "this needs a newer DuckDB",
                $"Load a newer one:\n\n    {DuckPackage}");
        DbConnection? connection = null;
        try
        {
            connection = (DbConnection)Activator.CreateInstance(type, "Data Source=:memory:")!;
            connection.Open();
            return connection;
        }
        catch (Exception e) when (e is DllNotFoundException or TypeInitializationException or TargetInvocationException
                                      or DbException)
        {
            connection?.Dispose();
            throw About($"{function}: DuckDB's native library could not be loaded", Spot.Call, "DuckDB did not start",
                "DuckDB cannot run here",
                $"Load the package that has the native library, {DuckPackage}. It has one for Windows, macOS and Linux, "
                + "on x64 and arm64.");
        }
    }

    private ArrowFrames Arrow(string function) => new(PackageAssembly(function, "Apache.Arrow"));

    private static DbCommand Command(DbConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            if (name.Length > 0) parameter.ParameterName = name;
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }

        // Rows are made as they are read, not all at once.
        command.GetType().GetProperty("UseStreamingMode")?.SetValue(command, true);
        return command;
    }

    private static void Execute(DbConnection connection, string sql, params (string, object?)[] parameters)
    {
        using var command = Command(connection, sql, parameters);
        command.ExecuteNonQuery();
    }

    private static string Quoted(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    // ---- what is given to DuckDB and Arrow

    // The columns of a frame or a plan, each with the one kind all its values are written as, and its rows in batches.
    private sealed record Feed(string[] Names, ArrowKind[] Kinds, Func<IEnumerable<FrameValue>> Batches);

    private sealed class Survey
    {
        private bool _int, _huge, _double, _decimal, _string, _bool, _day, _time;
        private int _scale;
        private decimal _largestDecimal;
        private BigInteger _largestWhole;

        public void See(string function, string name, string of, FrameColumn column, Spot at)
        {
            if (column.Type == FrameType.Any)
            {
                for (var row = 0; row < column.Length; row++)
                    switch (column[row])
                    {
                        case NilValue: break;
                        case IntValue number:
                            _int = true;
                            Whole(number.Value);
                            break;
                        case BigIntValue big:
                            _huge = true;
                            Whole(big.Value);
                            break;
                        case var other:
                            throw About($"{function}: column :{name}{of} holds {Blame.Shown(other)}, which has no SQL or Arrow type",
                                at, "Column of mixed values", $":{name}{of} holds {Blame.Describe(other)}",
                                "Make every value of the column the same type, such as with (str ...) in f/with, or drop it with f/drop.");
                    }

                return;
            }

            if (KindOf(column) is not var (type, days)) return;
            switch (type)
            {
                case FrameType.Int:
                    _int = true;
                    foreach (var value in ((FrameColumn.TypedColumn<long>)column).Cells) Whole(value);
                    break;
                case FrameType.Double: _double = true; break;
                case FrameType.Decimal:
                    _decimal = true;
                    var cells = ((FrameColumn.TypedColumn<decimal>)column).Cells;
                    for (var row = 0; row < cells.Length; row++)
                    {
                        if (column.IsMissing(row)) continue;
                        _scale = Math.Max(_scale, cells[row].Scale);
                        _largestDecimal = Math.Max(_largestDecimal, Math.Abs(cells[row]));
                    }

                    break;
                case FrameType.String: _string = true; break;
                case FrameType.Bool: _bool = true; break;
                case FrameType.Date:
                    if (days) _day = true;
                    else _time = true;
                    break;
            }

            void Whole(BigInteger value) => _largestWhole = BigInteger.Max(_largestWhole, BigInteger.Abs(value));
        }

        // Rows that are not written may have made the column of doubles, or of times, that eager would write.
        public void Widen(HashSet<(FrameType Type, bool Days)> made)
        {
            if (_int && made.Contains((FrameType.Double, false))
                     && made.All(k => k.Type is FrameType.Int or FrameType.Double)) _double = true;
            if (_day && made.Contains((FrameType.Date, false)) && made.All(k => k.Type == FrameType.Date)) _time = true;
        }

        public ArrowKind Kind(string function, string name, string of, Spot at)
        {
            var numbers = _int || _huge || _double || _decimal;
            var dates = _day || _time;
            var groups = (numbers ? 1 : 0) + (dates ? 1 : 0) + (_string ? 1 : 0) + (_bool ? 1 : 0);
            // A large int is in a column of any type, which is refused where it holds a double.
            if (groups > 1 || _double && (_decimal || _huge)) throw TwoKinds(function, name, of, at);
            if (_string) return new(ArrowType.String);
            if (_bool) return new(ArrowType.Bool);
            if (dates) return new(_time ? ArrowType.Time : ArrowType.Day);
            if (_double) return new(ArrowType.Double);
            if (_decimal)
                return ArrowFrames.Fits(_largestDecimal, _scale) && ArrowFrames.Fits(_largestWhole, _scale)
                    ? new(ArrowType.Decimal, _scale)
                    : throw TooBig();
            if (_huge)
                return ArrowFrames.Fits(_largestWhole, 0) ? new(ArrowType.Huge) : throw TooBig();
            // A column with no values at all is of strings, all missing.
            return new(_int ? ArrowType.Int : ArrowType.String);

            EvalException TooBig() => About($"{function}: column :{name}{of} has a number of more than 38 digits", at,
                "Number too large", $":{name}{of} does not fit in a SQL number",
                "Make it a double with (double ...), or a string with (str ...), in f/with.");
        }
    }

    private static EvalException TwoKinds(string function, string name, string of, Spot at) =>
        About($"{function}: column :{name}{of} is of one type in some rows and another in others", at,
            "Column of two types", $":{name}{of} does not have one type",
            "Make it one type where it is made, such as 0.0 rather than 0, or with (str ...).");

    // A plan is run again for its rows, and a function of the program's may then answer with another type.
    private static IEnumerable<FrameValue> Writable(
        IEnumerable<FrameValue> batches, string function, string[] names, ArrowKind[] kinds, string of, Spot at)
    {
        foreach (var batch in batches)
        {
            for (var i = 0; i < names.Length; i++)
                if (!ArrowFrames.CanWrite(batch.Columns[i], kinds[i])) throw TwoKinds(function, names[i], of, at);
            yield return batch;
        }
    }

    // A frame is surveyed once. A plan is run once to find the kind of each column and then again for its rows, so that
    // a file need not fit in memory and every batch is written as the same types.
    private Feed FeedOf(string function, SExprBase data, Spot at, string? table = null)
    {
        var of = table is null ? "" : $" of table {table}";
        Func<IEnumerable<FrameValue>> batches;
        Batches? opened = null;
        if (data is LazyFrameValue { Plan: var plan })
        {
            RequireRows(function, plan, at.Argument < 0 ? 0 : at.Argument);
            batches = () => (opened = Open(Optimize(plan), null, _ => false, new Run(DefaultBatch, true, function))).Rows;
        }
        else
        {
            var frame = (FrameValue)data;
            batches = () => Slices(frame, new Run(WriteBatch, false, function));
        }

        string[]? names = null;
        Survey[] surveys = [];
        foreach (var batch in batches())
        {
            if (names is null)
            {
                names = [.. batch.Columns.Select(c => c.Name)];
                surveys = [.. names.Select(_ => new Survey())];
            }

            for (var i = 0; i < names.Length; i++) surveys[i].See(function, names[i], of, batch.Columns[i], at);
        }

        if (names is null or [])
            throw About($"{function}: the data has no columns", at, "No columns", "this has no columns",
                "Give a frame that has at least one column.");
        for (var i = 0; i < names.Length; i++)
            if (opened?.Made.GetValueOrDefault(names[i]) is { } made)
                surveys[i].Widen(made);
        ArrowKind[] kinds = [.. surveys.Select((s, i) => s.Kind(function, names[i], of, at))];
        return new Feed(names, kinds, () => Writable(batches(), function, names, kinds, of, at));
    }

    // ---- loading a table

    // SQL ignores the case of names, and has no empty ones.
    private static void RequireSqlNames(string function, IReadOnlyList<string> names, Spot at)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (name.Length == 0)
                throw About($"{function}: a column has an empty name, which SQL cannot use", at, "Unnamed column",
                    "a column here has no name", "Name it first, with f/rename.");
            if (!seen.TryAdd(name, name))
                throw About($"{function}: columns :{seen[name]} and :{name} are one name to SQL, which ignores case", at,
                    "Two columns of one name", $":{name} is here twice to SQL", "Rename one, with f/rename.");
        }
    }

    private void Load(string function, DbConnection connection, string table, Feed feed, Spot at)
    {
        RequireSqlNames(function, feed.Names, at);
        var arrow = Arrow(function);
        Execute(connection, $"create table {Quoted(table)} ("
            + string.Join(", ", feed.Names.Select((n, i) => Quoted(n) + " " + feed.Kinds[i].Sql)) + ")");
        var create = connection.GetType().GetMethod("CreateArrowAppender", [typeof(string)])!;
        using var appender = (IDisposable)create.Invoke(connection, [table])!;
        var append = appender.GetType().GetMethod("AppendBatch")!;
        var schema = arrow.Schema(feed.Names, feed.Kinds);
        foreach (var batch in feed.Batches())
            if (batch.Height > 0)
                Unwrapped(() => append.Invoke(appender, [arrow.Batch(schema, batch, feed.Kinds)]));
    }

    // Reflection wraps what a method throws.
    private static T Unwrapped<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }

    // ---- queries

    private FrameValue RunSql(string query, IReadOnlyList<DuckTable> tables, IReadOnlyList<(string, object?)> parameters)
    {
        const string function = "duck/sql";
        using var connection = Connect(function);
        foreach (var table in tables)
            Load(function, connection, table.Name, FeedOf(function, table.Data, Spot.Arg(1), table.Name), Spot.Arg(1));
        Exception failure;
        try
        {
            using var command = Command(connection, query, [.. parameters]);
            using var reader = command.ExecuteReader();
            // Where there are several statements, the result of the last one that has columns.
            var result = new FrameValue([], 0);
            do
                if (reader.FieldCount > 0)
                    result = ReadAll(function, reader);
            while (reader.NextResult());
            return result;
        }
        catch (Exception e) when (e is DbException or InvalidOperationException)
        {
            failure = e;
        }

        // Thrown out of the catch, here and below, so that it is placed where it is thrown from.
        throw SqlError(failure, query, tables);
    }

    private static EvalException SqlError(Exception error, string query, IReadOnlyList<DuckTable> tables)
    {
        const string function = "duck/sql";
        // Its guess at a table is often one of DuckDB's own, which is no help.
        var said = string.Join('\n', error.Message.Replace("\r", "").Split('\n')
            .Where(line => !line.StartsWith("Did you mean \"", StringComparison.Ordinal)
                           || tables.Any(t => line.Contains($"\"{t.Name}\"", StringComparison.OrdinalIgnoreCase)))).TrimEnd();
        var first = said.Split('\n')[0];
        var table = Regex.Match(said, @"Table with name (\S+) does not exist");
        var hint = table.Success
            ? tables.Count == 0
                ? $"Pass the frame after the query, such as ({function} \"select * from {table.Groups[1].Value}\" {{\"{table.Groups[1].Value}\" df}})."
                : $"The tables this query can read are {Suggest.Join([.. tables.Select(t => t.Name)], "and")}."
            : "Correct the SQL where DuckDB says it is wrong.";
        var fault = new CallFault(Spot.Arg(0), "SQL error", "DuckDB cannot run this query")
        {
            Hint = hint,
            Whole = new Diagnostic("SQL error") { ActualIntro = "DuckDB says:", Actual = said }
        };
        return EvalException.About($"{function}: {first}", fault, error);
    }

    // ---- reading results

    // All the rows of the reader's result, as a frame.
    private static FrameValue ReadAll(string function, DbDataReader reader)
    {
        var columns = ResultColumns(function, reader);
        var rows = 0;
        while (reader.Read())
        {
            foreach (var column in columns) column.Read(reader);
            rows++;
        }

        return new FrameValue([.. columns.Select(c => c.Build())], rows);
    }

    private static ResultColumn[] ResultColumns(string function, DbDataReader reader)
    {
        var columns = new ResultColumn[reader.FieldCount];
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < columns.Length; i++)
        {
            var name = reader.GetName(i);
            if (!names.Add(name))
                throw About($"{function}: the result has two columns named {name}", Spot.Arg(0), "Two columns of one name",
                    $"{name} is here twice", $"Give one another name in the query, with AS, such as {name} as other_{name}.");
            columns[i] = ResultColumn.Of(function, name, i, reader);
        }

        return columns;
    }

    // Collects the values of one column of a result, and makes a column of the frame of them.
    private abstract class ResultColumn
    {
        public abstract void Read(DbDataReader reader);
        public abstract FrameColumn Build();

        public static ResultColumn Of(string function, string name, int at, DbDataReader reader)
        {
            var type = reader.GetFieldType(at);
            if (type == typeof(sbyte)) return Ints<sbyte>(v => v);
            if (type == typeof(short)) return Ints<short>(v => v);
            if (type == typeof(int)) return Ints<int>(v => v);
            if (type == typeof(long)) return Ints<long>(v => v);
            if (type == typeof(byte)) return Ints<byte>(v => v);
            if (type == typeof(ushort)) return Ints<ushort>(v => v);
            if (type == typeof(uint)) return Ints<uint>(v => v);
            if (type == typeof(ulong)) return Wholes<ulong>(v => v);
            if (type == typeof(Int128)) return Wholes<Int128>(v => (BigInteger)v);
            if (type == typeof(UInt128)) return Wholes<UInt128>(v => (BigInteger)v);
            if (type == typeof(BigInteger)) return Wholes<BigInteger>(v => v);
            if (type == typeof(float)) return Plain<float, double>(v => v, (c, m) => FrameColumn.Doubles(name, c, m));
            if (type == typeof(double)) return Plain<double, double>(v => v, (c, m) => FrameColumn.Doubles(name, c, m));
            if (type == typeof(decimal)) return Plain<decimal, decimal>(v => v, (c, m) => FrameColumn.Decimals(name, c, m));
            if (type == typeof(bool)) return Plain<bool, bool>(v => v, (c, m) => FrameColumn.Bools(name, c, m));
            if (type == typeof(string)) return Plain<string, string>(v => v, (c, m) => FrameColumn.Strings(name, c, m));
            if (type == typeof(Guid)) return Plain<Guid, string>(v => v.ToString(), (c, m) => FrameColumn.Strings(name, c, m));
            if (type == typeof(DateOnly))
                return Plain<DateOnly, DateTime>(v => v.ToDateTime(default), (c, m) => FrameColumn.Dates(name, c, m, true));
            if (type == typeof(DateTime))
                return Plain<DateTime, DateTime>(v => v, (c, m) => FrameColumn.Dates(name, c, m, false));
            // A column of only NULL has no type of its own.
            if (type == typeof(object) && reader.GetDataTypeName(at) == "SqlNull") return new Values(name, at);
            if (type == typeof(TimeOnly)) return new Values(name, at);
            throw Unsupported(function, name, reader.GetDataTypeName(at));

            Column<TFrom, long> Ints<TFrom>(Func<TFrom, long> convert) =>
                Plain<TFrom, long>(convert, (c, m) => FrameColumn.Ints(name, c, m));

            Column<TFrom, BigInteger> Wholes<TFrom>(Func<TFrom, BigInteger> convert) =>
                Plain<TFrom, BigInteger>(convert, (c, m) => ArrowFrames.Whole(name, c, m));

            Column<TFrom, T> Plain<TFrom, T>(Func<TFrom, T> convert, Func<T[], bool[]?, FrameColumn> make) =>
                new(function, name, at, convert, make);
        }

        public static EvalException Unsupported(string function, string name, string type) => About(
            $"{function}: column {name} is of the type {type}, which a frame cannot hold", Spot.Arg(0), "Unsupported column type",
            $"{name} is {type}", $"Make it text in the query, such as CAST({name} AS VARCHAR), or leave it out.");

        private static EvalException TooLarge(string function, string name) => About(
            $"{function}: column {name} has a value that a frame cannot hold", Spot.Arg(0), "Value out of range",
            $"{name} has a value too large or too small",
            $"Make it a double or a string in the query, such as CAST({name} AS VARCHAR).");

        private sealed class Column<TFrom, T>(
            string function, string name, int at, Func<TFrom, T> convert, Func<T[], bool[]?, FrameColumn> make) : ResultColumn
        {
            private T[] _cells = new T[16];
            private bool[]? _missing;
            private int _count;

            public override void Read(DbDataReader reader)
            {
                if (_count == _cells.Length)
                {
                    Array.Resize(ref _cells, _count * 2);
                    if (_missing is not null) Array.Resize(ref _missing, _count * 2);
                }

                if (reader.IsDBNull(at)) (_missing ??= new bool[_cells.Length])[_count] = true;
                else if (!TryRead(reader)) throw TooLarge(function, name);
                _count++;
            }

            // DuckDB holds dates and decimals that .NET has no value for.
            private bool TryRead(DbDataReader reader)
            {
                try
                {
                    _cells[_count] = convert(reader.GetFieldValue<TFrom>(at));
                    return true;
                }
                catch (Exception e) when (e is OverflowException or ArgumentException or InvalidCastException
                                              or FormatException or InvalidOperationException)
                {
                    return false;
                }
            }

            public override FrameColumn Build()
            {
                Array.Resize(ref _cells, _count);
                if (_missing is not null) Array.Resize(ref _missing, _count);
                var built = make(_cells, _missing);
                (_cells, _missing, _count) = (new T[16], null, 0);
                return built;
            }
        }

        private sealed class Values(string name, int at) : ResultColumn
        {
            private readonly System.Collections.Generic.List<SExprBase> _cells = [];

            public override void Read(DbDataReader reader) => _cells.Add(reader.IsDBNull(at)
                ? NilValue.Instance
                : new DotNetObject(reader.GetValue(at)));

            public override FrameColumn Build()
            {
                var built = FrameColumn.Any(name, [.. _cells]);
                _cells.Clear();
                return built;
            }
        }
    }

    // ---- Parquet

    private static bool IsPattern(string path) => path.AsSpan().IndexOfAny("*?[") >= 0;

    // The path as DuckDB is to be given it. It reads *, ? and [ as a pattern, so where there is a file of exactly this
    // name, each is put in brackets, which stands for itself alone.
    private static string ForDuck(string full) =>
        File.Exists(full) && IsPattern(full) ? Regex.Replace(full, @"[*?\[]", "[$0]") : full;

    // The full path of a file that is to be read, which is there, or is a pattern of files that are.
    private static string FileForDuck(string function, string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full) && !(IsPattern(path) && !Directory.Exists(full))) throw NoFile(function, path);
        return full;
    }

    private static string ParquetQuery(IEnumerable<string>? columns) =>
        $"select {(columns is null ? "*" : string.Join(", ", columns.Select(Quoted)))} from read_parquet($path)";

    private static EvalException ParquetError(string function, string path, string full, Exception error)
    {
        // Its words have full paths, of which the program wrote only the ends.
        var folder = Path.GetDirectoryName(full)! + Path.DirectorySeparatorChar;
        var written = Path.GetDirectoryName(path) is { Length: > 0 } given ? given + Path.DirectorySeparatorChar : "";
        var said = error.Message.Replace(folder, written).Replace(": : ", ": ").Split('\n')[0];
        if (said.Contains("failed to cast column"))
            return EvalException.About($"{function}: the files that {path} matches do not have the same types: {said}",
                new CallFault(Spot.Arg(0), "Files of different types", "these files differ")
                {
                    Hint = "Read each file with duck/read-parquet, give a column one type with f/with, and put them together with f/append."
                }, error);
        if (said.Contains("No files found"))
            return About($"{function}: no file matches {path}", Spot.Arg(0), "File not found", "nothing matches this",
                "Check the path. A relative path is looked for in the current folder.");
        if (said.Contains("magic bytes") || said.Contains("too small to be a Parquet"))
            return About($"{function}: {path} is not a Parquet file", Spot.Arg(0), "Not a Parquet file", "this is not Parquet",
                "Use f/read for a CSV or JSON file, or duck/read-arrow for an Arrow file.");
        return EvalException.About($"{function} cannot read {path}: {said}",
            new CallFault(Spot.Arg(0), "Cannot read the file", "DuckDB cannot read this")
            {
                Hint = "Check that the file is a Parquet file, and that you may read it."
            }, error);
    }

    // The columns of a file, as a frame of no rows.
    private FrameValue ParquetSchema(string function, string path, string full)
    {
        using var connection = Connect(function);
        Exception failure;
        try
        {
            using var command = Command(connection, ParquetQuery(null) + " limit 0", ("path", ForDuck(full)));
            using var reader = command.ExecuteReader();
            return new FrameValue([.. ResultColumns(function, reader).Select(c => c.Build())], 0);
        }
        catch (DbException e)
        {
            failure = e;
        }

        throw ParquetError(function, path, full, failure);
    }

    // The rows of a file a batch at a time: only the columns wanted, and at least one batch, so that the columns are told.
    private IEnumerable<FrameValue> ParquetRows(
        string function, string path, string full, FrameValue schema, IReadOnlySet<string>? wanted, int size)
    {
        var names = schema.Columns.Select(c => c.Name).Where(n => wanted is null || wanted.Contains(n)).ToList();
        // Rows cannot be counted without a column of them.
        var read = names.Count > 0 ? names : [schema.Columns[0].Name];
        using var connection = Connect(function);
        var command = Command(connection, ParquetQuery(read), ("path", ForDuck(full)));
        DbDataReader? reader = null;
        T Reading<T>(Func<T> step)
        {
            Exception failure;
            try
            {
                return step();
            }
            catch (DbException e)
            {
                failure = e;
            }

            throw ParquetError(function, path, full, failure);
        }

        try
        {
            reader = Reading(command.ExecuteReader);
            var columns = ResultColumns(function, reader);
            var first = true;
            for (var more = true; more;)
            {
                var rows = 0;
                while (rows < size && (more = Reading(reader.Read)))
                {
                    foreach (var column in columns) column.Read(reader);
                    rows++;
                }

                if (rows == 0 && !first) break;
                first = false;
                var made = columns.Select(c => c.Build()).ToImmutableArray();
                yield return new FrameValue(names.Count > 0 ? made : [], rows);
            }
        }
        finally
        {
            reader?.Dispose();
            command.Dispose();
        }
    }

    private FrameValue ReadParquet(string path)
    {
        const string function = "duck/read-parquet";
        var full = FileForDuck(function, path);
        var schema = ParquetSchema(function, path, full);
        var run = new Run(DefaultBatch, false, function);
        return Together([.. ParquetRows(function, path, full, schema, null, run.Size)], run.Verb);
    }

    private LazyFrameValue ScanParquet(string path, FrameSite site)
    {
        const string function = "duck/scan-parquet";
        var full = FileForDuck(function, path);
        var schema = ParquetSchema(function, path, full);
        return new LazyFrameValue(new ReaderSource("parquet", path,
            (wanted, size) => ParquetRows(function, path, full, schema, wanted, size)) { Site = site, Schema = schema });
    }

    // A file is made beside where it goes and moved there once it is whole, so that it is never left with only some of
    // the rows, and so that a plan can write over the file it reads.
    private static void Replace(string function, string path, Action<string> write)
    {
        var temporary = "";
        Exception failure;
        try
        {
            var full = (File.Exists(path) ? File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName : null)
                       ?? Path.GetFullPath(path);
            // A folder, or a file that may not be written, is refused here, as it is by f/write.
            if (File.Exists(full) || Directory.Exists(full)) new FileStream(full, FileMode.Open, FileAccess.Write).Dispose();
            temporary = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
            using (new FileStream(temporary, FileMode.CreateNew)) { }
            File.Delete(temporary);
            write(temporary);
            if (!OperatingSystem.IsWindows() && File.Exists(full))
                File.SetUnixFileMode(temporary, File.GetUnixFileMode(full));
            File.Move(temporary, full, overwrite: true);
            return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failure = e;
        }
        finally
        {
            try
            {
                if (temporary.Length > 0) File.Delete(temporary);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // What stopped the writing is what is said.
            }
        }

        throw CannotUse(function, "write", path, 1, failure);
    }

    private IntValue WriteParquet(SExprBase data, string path)
    {
        const string function = "duck/write-parquet";
        using var connection = Connect(function);
        var feed = FeedOf(function, data, Spot.Arg(0));
        var rows = 0L;
        var counted = feed with { Batches = () => feed.Batches().Select(b => { rows += b.Height; return b; }) };
        Load(function, connection, "data", counted, Spot.Arg(0));
        Replace(function, path, temporary => Copy(connection, temporary));
        return Numbers.Int(rows);
    }

    // A disk that fills is said as other failures to write are.
    private static void Copy(DbConnection connection, string path)
    {
        Exception failure;
        try
        {
            Execute(connection, "copy data to $path (format parquet)", ("path", path));
            return;
        }
        catch (DbException e)
        {
            failure = e;
        }

        throw new IOException(failure.Message, failure);
    }

    // ---- Arrow files

    // The reader for a file's format: a file, which starts and ends ARROW1, or else a stream.
    private (ArrowFrames Arrow, IDisposable Reader, FrameValue Schema, Func<object?> Next) OpenArrow(
        string function, string path, string full)
    {
        var arrow = Arrow(function);
        var file = Reading(function, path, full, File.OpenRead);
        try
        {
            Span<byte> start = stackalloc byte[8];
            var read = file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            file.Position = 0;
            var isFile = read >= 6 && start[..6].SequenceEqual("ARROW1"u8);
            var isStream = read >= 4 && start[..4].SequenceEqual(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
            if (!isFile && !isStream)
                throw About($"{function}: {path} is not an Arrow file", Spot.Arg(0), "Not an Arrow file", "this is not Arrow",
                    "Use f/read for a CSV or JSON file, or duck/read-parquet for a Parquet file.");
            var reader = arrow.New(isFile ? "Ipc.ArrowFileReader" : "Ipc.ArrowStreamReader", file);
            var next = reader.GetType().GetMethod("ReadNextRecordBatch", System.Type.EmptyTypes)!;
            object? Next() => ArrowStep(function, path, () => Unwrapped(() => next.Invoke(reader, null)));
            // The first batch is read to have the schema, which the reader knows only then.
            var first = Next();
            var schema = reader.GetType().GetProperty("Schema")!.GetValue(reader)!;
            var held = true;
            var empty = ArrowStep(function, path, () => arrow.Empty(schema,
                (name, type) => ArrowUnsupported(function, name, type)));
            return (arrow, (IDisposable)reader, empty, () =>
            {
                if (!held) return Next();
                held = false;
                return first;
            });
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private static EvalException ArrowUnsupported(string function, string column, string type) => About(
        $"{function}: column {column} is of the Arrow type {type}, which a frame cannot hold", Spot.Arg(0),
        "Unsupported column type", $"{column} is {type}", "Leave the column out, or save it as text or numbers.");

    private static EvalException ArrowDamaged(string function, string path, Exception? cause = null) => EvalException.About(
        $"{function}: {path} is damaged, or is compressed",
        new CallFault(Spot.Arg(0), "Cannot read the Arrow file", "this cannot be read")
        {
            Hint = "Arrow files that are compressed cannot be read. Save it without compression, "
                   + "which pyarrow does with compression=\"uncompressed\"."
        }, cause);

    private static T ArrowStep<T>(string function, string path, Func<T> step)
    {
        Exception failure;
        try
        {
            return step();
        }
        catch (Exception e) when (e is not EvalException)
        {
            failure = e;
        }

        throw ArrowDamaged(function, path, failure);
    }

    private IEnumerable<FrameValue> ArrowRows(string function, string path, string full, IReadOnlySet<string>? wanted)
    {
        var (arrow, reader, schema, next) = OpenArrow(function, path, full);
        using (reader)
        {
            var keep = schema.Columns.Where(c => wanted is null || wanted.Contains(c.Name)).Select(c => c.Name).ToList();
            var any = false;
            while (next() is { } batch)
            {
                var frame = ArrowStep(function, path, () => arrow.Frame(batch, schema,
                    (name, type) => ArrowUnsupported(function, name, type)));
                ((IDisposable)batch).Dispose();
                any = true;
                yield return new FrameValue([.. keep.Select(n => frame.Column(n)!)], frame.Height);
            }

            if (!any) yield return new FrameValue([.. keep.Select(n => schema.Column(n)!)], 0);
        }
    }

    private FrameValue ReadArrow(string path)
    {
        const string function = "duck/read-arrow";
        var full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw NoFile(function, path);
        var run = new Run(DefaultBatch, false, function);
        return Together([.. ArrowRows(function, path, full, null)], run.Verb);
    }

    private LazyFrameValue ScanArrow(string path, FrameSite site)
    {
        const string function = "duck/scan-arrow";
        var full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw NoFile(function, path);
        var (_, reader, schema, _) = OpenArrow(function, path, full);
        reader.Dispose();
        return new LazyFrameValue(new ReaderSource("arrow", path,
            (wanted, _) => ArrowRows(function, path, full, wanted)) { Site = site, Schema = schema });
    }

    private IntValue WriteArrow(SExprBase data, string path)
    {
        const string function = "duck/write-arrow";
        var arrow = Arrow(function);
        var feed = FeedOf(function, data, Spot.Arg(0));
        var rows = 0L;
        Replace(function, path, temporary =>
        {
            using var file = new FileStream(temporary, FileMode.CreateNew);
            var schema = arrow.Schema(feed.Names, feed.Kinds);
            var writer = arrow.New("Ipc.ArrowFileWriter", file, schema);
            using var disposing = (IDisposable)writer;
            var write = writer.GetType().GetMethod("WriteRecordBatch")!;
            writer.GetType().GetMethod("WriteStart", System.Type.EmptyTypes)!.Invoke(writer, null);
            foreach (var batch in feed.Batches())
            {
                if (batch.Height == 0) continue;
                using var record = (IDisposable)arrow.Batch(schema, batch, feed.Kinds);
                Unwrapped(() => write.Invoke(writer, [record]));
                rows += batch.Height;
            }

            writer.GetType().GetMethod("WriteEnd", System.Type.EmptyTypes)!.Invoke(writer, null);
        });
        return Numbers.Int(rows);
    }
}
