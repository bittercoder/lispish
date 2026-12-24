using System.Collections.Immutable;
using System.Text;
using BenchmarkDotNet.Attributes;
using Lispish;

/// <summary>
/// Expressions and summaries over the columns of a large frame, as a program writes them, so what is timed is all that
/// running one does. The data is the same every run. Run with (BenchmarkDotNet 0.15.8 needs --inProcess on .NET 11):
/// dotnet run -c Release --project benchmarks/Lispish.Benchmarks -- --filter '*Frame*' --job short --inProcess
/// </summary>
[MemoryDiagnoser]
public class FrameExpressionBenchmarks
{
    [Params(1_000_000, 10_000_000)] public int Rows;

    private Evaluator _evaluator = null!;
    private readonly Dictionary<string, SExprBase> _parsed = [];

    [GlobalSetup]
    public void Setup()
    {
        _evaluator = new Evaluator();
        var frame = Data(Rows);
        _evaluator.Define("bench-data", _ => frame);
        _evaluator.EvalAll("(require lispish.frames :as f) (define t (bench-data))");
    }

    private static FrameValue Data(int rows)
    {
        var random = new Random(42);
        var i = new long[rows];
        var j = new long[rows];
        var x = new double[rows];
        var y = new double[rows];
        var m = new decimal[rows];
        var k = new long[rows];
        var s = new string[rows];
        var d = new DateTime[rows];
        var nilInts = new long[rows];
        var nilDoubles = new double[rows];
        var intsMissing = new bool[rows];
        var doublesMissing = new bool[rows];
        var names = Enumerable.Range(0, 100).Select(n => "group-" + n).ToArray();
        var start = new DateTime(2020, 1, 1);
        for (var row = 0; row < rows; row++)
        {
            i[row] = random.Next(-1000, 1000);
            j[row] = random.Next(1, 1000);
            x[row] = random.NextDouble() * 200 - 100;
            y[row] = random.NextDouble() + 0.5;
            m[row] = random.Next(0, 100_000) / 100m;
            k[row] = random.Next(0, 100);
            s[row] = names[random.Next(0, 100)];
            d[row] = start.AddDays(random.Next(0, 2000));
            intsMissing[row] = random.Next(10) == 0;
            doublesMissing[row] = random.Next(10) == 0;
            nilInts[row] = intsMissing[row] ? 0 : random.Next(-1000, 1000);
            nilDoubles[row] = doublesMissing[row] ? 0 : random.NextDouble();
        }

        return new FrameValue(
        [
            FrameColumn.Ints("i", i, null), FrameColumn.Ints("j", j, null), FrameColumn.Doubles("x", x, null),
            FrameColumn.Doubles("y", y, null), FrameColumn.Decimals("m", m, null), FrameColumn.Ints("k", k, null),
            FrameColumn.Strings("s", s, null), FrameColumn.Dates("d", d, null, days: true),
            FrameColumn.Ints("ni", nilInts, intsMissing), FrameColumn.Doubles("nx", nilDoubles, doublesMissing)
        ], rows);
    }

    private SExprBase Run(string source)
    {
        if (!_parsed.TryGetValue(source, out var parsed)) _parsed[source] = parsed = Parser.Parse(source);
        return _evaluator.Eval(parsed);
    }

    [Benchmark] public SExprBase IntAdd() => Run("(f/with t :r (+ :i :j))");
    [Benchmark] public SExprBase IntMultiply() => Run("(f/with t :r (* :i :j))");
    [Benchmark] public SExprBase IntAddConstant() => Run("(f/with t :r (+ :i 1))");
    [Benchmark] public SExprBase DoubleMultiply() => Run("(f/with t :r (* :x :y))");
    [Benchmark] public SExprBase IntTimesDouble() => Run("(f/with t :r (* :i :y))");
    [Benchmark] public SExprBase DoubleExpression() => Run("(f/with t :r (/ (- :x :y) (+ :y 1.0)))");
    [Benchmark] public SExprBase DecimalMultiply() => Run("(f/with t :r (* :m :m))");
    [Benchmark] public SExprBase NilIntAdd() => Run("(f/with t :r (+ :ni :j))");
    [Benchmark] public SExprBase NilDoubleMultiply() => Run("(f/with t :r (* :nx :y))");
    [Benchmark] public SExprBase CompareInt() => Run("(f/with t :r (> :i 0))");
    [Benchmark] public SExprBase CompareDouble() => Run("(f/with t :r (< :x :y))");
    [Benchmark] public SExprBase CompareNil() => Run("(f/with t :r (> :nx 0.5))");
    [Benchmark] public SExprBase CompareDate() => Run("(f/with t :r (< :d (new System.DateOnly 2023 1 1)))");
    [Benchmark] public SExprBase Where() => Run("(f/where t (> :x 0.0))");
    [Benchmark] public SExprBase WhereBoth() => Run("(f/where t (and (> :x 0.0) (< :i 0)))");
    [Benchmark] public SExprBase If() => Run("(f/with t :r (if (> :x 0.0) :x :y))");
    [Benchmark] public SExprBase SumInt() => Run("(f/agg t :r (sum :i))");
    [Benchmark] public SExprBase SumDouble() => Run("(f/agg t :r (sum :x))");
    [Benchmark] public SExprBase MeanNilDouble() => Run("(f/agg t :r (mean :nx))");
    [Benchmark] public SExprBase MinMaxInt() => Run("(f/agg t :a (min :i) :b (max :i))");
    [Benchmark] public SExprBase MinMaxDouble() => Run("(f/agg t :a (min :x) :b (max :x))");
    [Benchmark] public SExprBase Count() => Run("(f/agg t :a (count) :b (count :ni))");
    [Benchmark] public SExprBase GroupByInt() => Run("(f/agg (f/group-by t :k) :n (count) :s (sum :i) :m (mean :x))");
    [Benchmark] public SExprBase GroupByString() => Run("(f/agg (f/group-by t :s) :n (count) :total (sum :i) :m (max :x))");
}

/// <summary>Reading a file of 1M rows, and joining 1M rows to 100.</summary>
[MemoryDiagnoser]
public class FrameReadAndJoinBenchmarks
{
    private Evaluator _evaluator = null!;
    private string _file = null!;
    private SExprBase _read = null!, _join = null!;

    [GlobalSetup]
    public void Setup()
    {
        _evaluator = new Evaluator();
        _file = Path.Combine(Path.GetTempPath(), "lispish-frame-benchmark.csv");
        var random = new Random(42);
        var text = new StringBuilder("id,key,amount,name\n");
        for (var row = 0; row < 1_000_000; row++)
            text.Append(row).Append(',').Append(random.Next(100)).Append(',')
                .Append((random.NextDouble() * 100).ToString("F3", System.Globalization.CultureInfo.InvariantCulture))
                .Append(",name-").Append(random.Next(1000)).Append('\n');
        File.WriteAllText(_file, text.ToString());
        var path = _file.Replace("\\", "\\\\");
        _evaluator.EvalAll($"""
            (require lispish.frames :as f)
            (define t (f/read "{path}"))
            (define keys (f/columns :key (apply vector (range 100)) :label (apply vector (map str (range 100)))))
            """);
        _read = Parser.Parse($"(f/read \"{path}\")");
        _join = Parser.Parse("(f/join t keys :on :key)");
    }

    [GlobalCleanup]
    public void Cleanup() => File.Delete(_file);

    [Benchmark] public SExprBase ReadCsv() => _evaluator.Eval(_read);
    [Benchmark] public SExprBase Join() => _evaluator.Eval(_join);
}

/// <summary>
/// The same work on the same frame done by lispish.frames and by DuckDB through duck/sql, which copies the frame into a
/// new database on every call and reads the result back into a frame. HandOver does that copy and asks for almost
/// nothing, and Start copies nothing.
/// </summary>
[MemoryDiagnoser]
public class FrameDuckBenchmarks
{
    [Params(100_000, 1_000_000)] public int Rows;

    private Evaluator _evaluator = null!;
    private readonly Dictionary<string, SExprBase> _parsed = [];

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        var k = new long[Rows];
        var i = new long[Rows];
        var x = new double[Rows];
        var s = new string[Rows];
        var names = Enumerable.Range(0, 100).Select(n => "group-" + n).ToArray();
        for (var row = 0; row < Rows; row++)
        {
            k[row] = random.Next(0, 100);
            i[row] = random.Next(-1000, 1000);
            x[row] = random.NextDouble() * 200 - 100;
            s[row] = names[random.Next(0, 100)];
        }

        var frame = new FrameValue(
        [
            FrameColumn.Ints("k", k, null), FrameColumn.Ints("i", i, null), FrameColumn.Doubles("x", x, null),
            FrameColumn.Strings("s", s, null)
        ], Rows);
        _evaluator = new Evaluator();
        _evaluator.Define("bench-data", _ => frame);
        _evaluator.EvalAll("""
            (require lispish.frames :as f)
            (require lispish.duck :as duck)
            (define t (bench-data))
            (define keys (f/columns :k (apply vector (range 100)) :label (apply vector (map str (range 100)))))
            """);
    }

    private SExprBase Run(string source)
    {
        if (!_parsed.TryGetValue(source, out var parsed)) _parsed[source] = parsed = Parser.Parse(source);
        return _evaluator.Eval(parsed);
    }

    private SExprBase Sql(string query) => Run($$"""(duck/sql "{{query}}" {"t" t})""");

    [Benchmark] public SExprBase Start() => Run("(duck/sql \"select 1 as one\")");
    [Benchmark] public SExprBase HandOver() => Sql("select count(*) as n from t");

    [Benchmark] public SExprBase FramesGroupBy() => Run("(f/agg (f/group-by t :k) :n (count) :s (sum :i) :m (mean :x))");

    [Benchmark] public SExprBase DuckGroupBy() =>
        Sql("select k, count(*) as n, sum(i)::bigint as s, avg(x) as m from t group by k");

    [Benchmark] public SExprBase FramesFilter() => Run("(f/where t (> :x 0.0))");
    [Benchmark] public SExprBase DuckFilter() => Sql("select * from t where x > 0");

    [Benchmark] public SExprBase FramesJoin() => Run("(f/join t keys :on :k)");

    [Benchmark] public SExprBase DuckJoin() =>
        Run("""(duck/sql "select t.*, keys.label from t join keys using (k)" {"t" t "keys" keys})""");
}

/// <summary>Expressions that no loop over a column does, which call a function for each row, beside one that has a loop.</summary>
[MemoryDiagnoser]
public class FramePerRowBenchmarks
{
    private const int Rows = 1_000_000;

    private Evaluator _evaluator = null!;
    private SExprBase _kernel = null!, _core = null!, _own = null!, _member = null!;

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        var i = new long[Rows];
        var s = new string[Rows];
        for (var row = 0; row < Rows; row++)
        {
            i[row] = random.Next(-1000, 1000);
            s[row] = "group-" + random.Next(0, 100);
        }

        var frame = new FrameValue([FrameColumn.Ints("i", i, null), FrameColumn.Strings("s", s, null)], Rows);
        _evaluator = new Evaluator();
        _evaluator.Define("bench-data", _ => frame);
        _evaluator.EvalAll("(require lispish.frames :as f) (define t (bench-data)) (define (next n) (+ n 1))");
        _kernel = Parser.Parse("(f/with t :r (+ :i 1))");
        _core = Parser.Parse("(f/with t :r (str :i))");
        _own = Parser.Parse("(f/with t :r (next :i))");
        _member = Parser.Parse("(f/with t :r (.ToUpper :s))");
    }

    [Benchmark] public SExprBase Kernel() => _evaluator.Eval(_kernel);
    [Benchmark] public SExprBase CoreFunction() => _evaluator.Eval(_core);
    [Benchmark] public SExprBase OwnFunction() => _evaluator.Eval(_own);
    [Benchmark] public SExprBase DotNetMember() => _evaluator.Eval(_member);
}

/// <summary>
/// The core functions that have a loop over columns, each also with that loop turned off, so that it is called once for
/// each row.
/// </summary>
[MemoryDiagnoser]
public class FrameFunctionBenchmarks
{
    private const int Rows = 1_000_000;

    [Params("(inc :i)", "(dec :x)", "(abs :i)", "(abs :x)", "(quot :i :j)", "(rem :i :j)", "(mod :i :j)", "(min :i :j)",
        "(max :x 0.0)", "(min :i :x)", "(even? :i)", "(zero? :i)", "(double :i)", "(int :x)")]
    public string Expression = "";

    [Params(false, true)] public bool PerRow;

    private Evaluator _evaluator = null!;
    private SExprBase _with = null!;

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        var i = new long[Rows];
        var j = new long[Rows];
        var x = new double[Rows];
        for (var row = 0; row < Rows; row++)
        {
            i[row] = random.Next(-1000, 1000);
            j[row] = random.Next(1, 1000);
            x[row] = random.NextDouble() * 200 - 100;
        }

        var frame = new FrameValue(
            [FrameColumn.Ints("i", i, null), FrameColumn.Ints("j", j, null), FrameColumn.Doubles("x", x, null)], Rows);
        _evaluator = new Evaluator { NoFrameLoops = PerRow };
        _evaluator.Define("bench-data", _ => frame);
        _evaluator.EvalAll("(require lispish.frames :as f) (define t (bench-data))");
        _with = Parser.Parse($"(f/with t :r {Expression})");
    }

    [Benchmark] public SExprBase With() => _evaluator.Eval(_with);
}
