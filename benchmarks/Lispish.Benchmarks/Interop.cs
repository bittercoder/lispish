using BenchmarkDotNet.Attributes;
using Lispish;

/// <summary>
/// The cost of calling into .NET: finding the member, choosing the overload and invoking it. Each benchmark does a
/// thousand operations in a Lispish loop, so the time per operation is the result divided by 1000.
/// Run with: dotnet run -c Release --project benchmarks/Lispish.Benchmarks -- --filter '*Interop*'
/// </summary>
[MemoryDiagnoser]
public class InteropBenchmarks
{
    private Evaluator _evaluator = null!;
    private readonly Dictionary<string, SExprBase> _calls = [];

    [GlobalSetup]
    public void Setup()
    {
        _evaluator = new Evaluator();
        foreach (var form in Parser.ParseAll("""
            (def s "hello world")
            (def sb (new System.Text.StringBuilder))
            (def d (new System.DateTime 2020 1 1))
            (def span (System.TimeSpan:FromSeconds 5))
            (defn static-loop [n acc] (if (= n 0) acc (static-loop (- n 1) (System.Math:Max n 3))))
            (defn instance-loop [n acc] (if (= n 0) acc (instance-loop (- n 1) (.Length (.ToUpper s)))))
            (defn overload-loop [n acc] (if (= n 0) acc (overload-loop (- n 1) (.Length (.Substring s 2 3)))))
            (defn property-loop [n acc] (if (= n 0) acc (property-loop (- n 1) (.Length s))))
            (defn construct-loop [n acc] (if (= n 0) acc (construct-loop (- n 1) (new System.Text.StringBuilder "x"))))
            (defn append-loop [n acc] (if (= n 0) acc (append-loop (- n 1) (.Append sb "x"))))
            (defn operator-loop [n acc] (if (= n 0) acc (operator-loop (- n 1) (+ d span))))
            (defn lambda-loop [n acc]
              (if (= n 0) acc (lambda-loop (- n 1) (.Count (.Where (list 1 2 3) (fn [x] (> x n)))))))
            (defn list-arg-loop [n acc]
              (if (= n 0) acc (list-arg-loop (- n 1) (.Count (new System.Collections.Generic.List<int> (list 1 2 3))))))
            """))
            _evaluator.Eval(form);

        foreach (var name in new[] { "static", "instance", "overload", "property", "construct", "append", "operator", "lambda", "list-arg" })
            _calls[name] = Parser.Parse($"({name}-loop 1000 0)");
    }

    [Benchmark] public SExprBase StaticMethod() => _evaluator.Eval(_calls["static"]);
    [Benchmark] public SExprBase InstanceMethod() => _evaluator.Eval(_calls["instance"]);
    [Benchmark] public SExprBase OverloadedMethod() => _evaluator.Eval(_calls["overload"]);
    [Benchmark] public SExprBase PropertyRead() => _evaluator.Eval(_calls["property"]);
    [Benchmark] public SExprBase Constructor() => _evaluator.Eval(_calls["construct"]);
    [Benchmark] public SExprBase Append() => _evaluator.Eval(_calls["append"]);
    [Benchmark] public SExprBase Operator() => _evaluator.Eval(_calls["operator"]);
    [Benchmark] public SExprBase LambdaArgument() => _evaluator.Eval(_calls["lambda"]);
    [Benchmark] public SExprBase ListArgument() => _evaluator.Eval(_calls["list-arg"]);
}
