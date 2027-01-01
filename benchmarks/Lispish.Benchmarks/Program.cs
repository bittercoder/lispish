using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Lispish;

// --process-cost [count]: the heap that each suspended process keeps, which is exact, unlike a time.
// --real-process-cost [count]: the same for processes that spawn made.
if (args is ["--real-process-cost", ..])
{
    var count = args.Length > 1 ? int.Parse(args[1]) : 100_000;
    Console.WriteLine($"{RealProcesses.RetainedBytes(count, args is [_, _, "hold"]):F0} bytes per waiting process ({count:N0} processes)");
    return;
}

if (args is ["--process-cost", ..])
{
    var count = args.Length > 1 ? int.Parse(args[1]) : 100_000;
    Console.WriteLine($"{Processes.RetainedBytes(count):F0} bytes per suspended process ({count:N0} processes)");
    return;
}

if (args is ["--startup"])
{
    Startup.Measure();
    return;
}

// --program name [seconds]: what a run of a program in benchmarks/programs takes and allocates.
if (args is ["--program", var program, .. var rest])
{
    Programs.Measure(program, rest is [var seconds] ? double.Parse(seconds) : 5);
    return;
}

// --types [functions]: what typed calls, checking and completion cost.
if (args is ["--types", .. var size])
{
    Types.Measure(size is [var n] ? int.Parse(n) : 1000);
    return;
}

if (args is ["--web-startup"])
{
    await Web.Startup();
    return;
}

// --web [requests] [concurrency] [path]: what a request to benchmarks/web-app costs.
if (args is ["--web", .. var load])
{
    await Web.Measure(load is [var n, ..] ? int.Parse(n) : 20_000, load is [_, var c, ..] ? int.Parse(c) : 8,
        load is [_, _, var path] ? path : null);
    return;
}

BenchmarkSwitcher.FromAssembly(typeof(EvaluatorBenchmarks).Assembly).Run(args);

/// <summary>
/// Evaluation speed of typical programs. Each benchmark defines its functions once in setup, then times a single call.
/// Run with: dotnet run -c Release --project benchmarks/Lispish.Benchmarks -- --filter '*'
/// </summary>
[MemoryDiagnoser]
public class EvaluatorBenchmarks
{
    private Evaluator _evaluator = null!;
    private SExprBase _fib = null!, _loop = null!, _floatLoop = null!, _lazy = null!, _generic = null!, _macros = null!;

    // Each benchmark has a setup of its own, so that only its program is run to check it.
    private void Define()
    {
        _evaluator = new Evaluator();
        foreach (var form in Parser.ParseAll("""
            (defn fib [n] (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))
            (defn sum-to [n acc] (if (= n 0) acc (sum-to (- n 1) (+ acc n))))
            (defn sum-floats [n acc] (if (= n 0) acc (sum-floats (- n 1) (+ acc 0.5))))
            (defn numbers-from [n] (lazy-seq (cons n (numbers-from (+ n 1)))))
            (defn small? [n] (< n 5))
            (defn big? [n] (< 100 n))
            (defrecord circle [radius])
            (defrecord rect [width height])
            (defgeneric area [shape])
            (defmethod area [(s circle)] (* 3 (:radius s) (:radius s)))
            (defmethod area [(s rect)] (* (:width s) (:height s)))
            (def c (circle 2))
            (def r (rect 3 4))
            (defn count-small [n acc] (if (= n 0) acc (count-small (- n 1) (cond (< n 5) (+ acc 1) :else (and true acc)))))
            (defn areas [n acc] (if (= n 0) acc (areas (- n 1) (+ acc (area c) (area r)))))
            """))
            _evaluator.Eval(form);

        _fib = Parser.Parse("(fib 22)");
        _loop = Parser.Parse("(sum-to 100000 0)");
        _floatLoop = Parser.Parse("(sum-floats 100000 0.0)");
        _lazy = Parser.Parse("(first (drop 2000 (filter big? (map (fn [n] (+ n 1)) (numbers-from 0)))))");
        _generic = Parser.Parse("(areas 20000 0)");
        _macros = Parser.Parse("(count-small 100000 0)");
    }

    [GlobalSetup(Target = nameof(Fib22))]
    public void SetupFib22()
    {
        Define();
        Expect.Result(Fib22(), "17711");
    }

    [GlobalSetup(Target = nameof(TailLoopIntegers))]
    public void SetupTailLoopIntegers()
    {
        Define();
        Expect.Result(TailLoopIntegers(), "5000050000");
    }

    [GlobalSetup(Target = nameof(TailLoopDoubles))]
    public void SetupTailLoopDoubles()
    {
        Define();
        Expect.Result(TailLoopDoubles(), "50000.0");
    }

    [GlobalSetup(Target = nameof(LazyPipeline))]
    public void SetupLazyPipeline()
    {
        Define();
        Expect.Result(LazyPipeline(), "2101");
    }

    [GlobalSetup(Target = nameof(GenericDispatch))]
    public void SetupGenericDispatch()
    {
        Define();
        Expect.Result(GenericDispatch(), "480000");
    }

    [GlobalSetup(Target = nameof(MacroLoop))]
    public void SetupMacroLoop()
    {
        Define();
        Expect.Result(MacroLoop(), "4");
    }

    [Benchmark] public SExprBase Fib22() => _evaluator.Eval(_fib);
    [Benchmark] public SExprBase TailLoopIntegers() => _evaluator.Eval(_loop);
    [Benchmark] public SExprBase TailLoopDoubles() => _evaluator.Eval(_floatLoop);
    [Benchmark] public SExprBase LazyPipeline() => _evaluator.Eval(_lazy);
    [Benchmark] public SExprBase GenericDispatch() => _evaluator.Eval(_generic);
    [Benchmark] public SExprBase MacroLoop() => _evaluator.Eval(_macros);
}
