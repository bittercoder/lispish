using BenchmarkDotNet.Attributes;
using Lispish;

// Benchmarks of the evaluator itself: calls, loops, special forms, macros, starting up and awaiting. Every program is
// checked in setup, so that one which has stopped doing what it says is reported as failed rather than timed. How to run
// them, and the figures to compare with, are in evaluator-baseline.md.

/// <summary>Checks of what the programs give.</summary>
internal static class Expect
{
    public static void Value(Evaluator evaluator, string source, string expected)
    {
        var actual = evaluator.EvalAll(source).ToSyntax();
        if (actual != expected)
            throw new InvalidOperationException($"Benchmark program {source} gave {actual}, not {expected}");
    }

    public static void Result(SExprBase actual, string expected)
    {
        if (actual.ToSyntax() != expected)
            throw new InvalidOperationException($"Benchmark program gave {actual.ToSyntax()}, not {expected}");
    }
}

/// <summary>
/// An expression evaluated ten times in the body of a function that calls itself in tail position, with x bound to 7. The
/// reported time and allocation are for one evaluation of the expression, with a tenth of one turn of the loop.
/// </summary>
internal static class Repeated
{
    public const int Turns = 1000;
    public const int Copies = 10;
    public const int Operations = Turns * Copies;

    public static SExprBase Define(Evaluator evaluator, string expression, bool async = false)
    {
        var body = string.Join(" ", Enumerable.Repeat(expression, Copies));
        var again = async ? "(await (repeated (- k 1) x))" : "(repeated (- k 1) x)";
        evaluator.EvalAll($"({(async ? "define-async" : "define")} (repeated k x) {body} (if (= k 0) x {again}))");
        return Parser.Parse($"(repeated {Turns - 1} 7)");
    }
}

/// <summary>Calls of functions: closures, rest parameters, built-ins and the functions of the core library.</summary>
[MemoryDiagnoser]
public class EvalCallBenchmarks
{
    // The expression, and what it gives when x is 7.
    private static readonly Dictionary<string, (string Code, string Expected)> Cases = new()
    {
        ["nothing"] = ("x", "7"),
        ["function"] = ("(identity-of x)", "7"),
        ["closure"] = ("(add-captured x)", "12"),
        ["lambda-in-place"] = ("((lambda (a) a) x)", "7"),
        ["rest-parameter"] = ("(rest-of x x x)", "(7 7)"),
        ["builtin-binary"] = ("(+ x 1)", "8"),
        ["builtin-array"] = ("(+ x 1 2)", "10"),
        ["apply"] = ("(apply + numbers)", "55"),
        ["core-count"] = ("(count numbers)", "10"),
        ["core-nth"] = ("(nth 3 numbers)", "4"),
        ["core-reduce"] = ("(reduce + 0 numbers)", "55"),
        ["core-some"] = ("(some seven? numbers)", "true"),
        ["core-map"] = ("(count (map identity-of numbers))", "10")
    };

    private Evaluator _evaluator = null!;
    private SExprBase _run = null!;

    [ParamsSource(nameof(Names))] public string Call = "";

    public static IEnumerable<string> Names => Cases.Keys;

    [GlobalSetup]
    public void Setup()
    {
        _evaluator = new Evaluator();
        _evaluator.EvalAll("""
            (define (identity-of a) a)
            (define add-captured (let (five 5) (lambda (a) (+ a five))))
            (define (rest-of a & more) more)
            (define (seven? n) (= n 7))
            (define numbers (list 1 2 3 4 5 6 7 8 9 10))
            """);
        var (code, expected) = Cases[Call];
        Expect.Value(_evaluator, $"(let (x 7) {code})", expected);
        _run = Repeated.Define(_evaluator, code);
        Expect.Result(_evaluator.Eval(_run), "7");
    }

    [Benchmark(OperationsPerInvoke = Repeated.Operations)] public SExprBase Run() => _evaluator.Eval(_run);
}

/// <summary>
/// The dispatch of special forms. Each form holds as little as it can, so that finding and running it is most of what is
/// timed. "none" is the same loop with a symbol where the form would be, and is what to subtract.
/// </summary>
[MemoryDiagnoser]
public class EvalFormBenchmarks
{
    // The form, then an expression to check it by, in which {0} stands for the form and x is 7, and what that gives.
    private static readonly Dictionary<string, (string Code, string Check, string Expected)> Cases = new()
    {
        ["none"] = ("x", "{0}", "7"),
        ["quote"] = ("(quote a)", "{0}", "a"),
        ["quasiquote"] = ("`(a ,x)", "{0}", "(a 7)"),
        ["if"] = ("(if x x x)", "{0}", "7"),
        ["cond"] = ("(cond x x)", "{0}", "7"),
        ["and"] = ("(and x x)", "{0}", "7"),
        ["or"] = ("(or x x)", "{0}", "7"),
        ["do"] = ("(do x x)", "{0}", "7"),
        ["let"] = ("(let (y x) y)", "{0}", "7"),
        ["lambda"] = ("(lambda () x)", "({0})", "7"),
        ["lazy-seq"] = ("(lazy-seq (list x))", "(first {0})", "7"),
        ["define"] = ("(define y x)", "(do {0} y)", "7"),
        ["set!"] = ("(set! x 7)", "(do {0} x)", "7"),
        ["try"] = ("(try x (finally x))", "{0}", "7"),
        ["typeof"] = ("(typeof System.Int64)", "(instance? {0} x)", "true"),
        ["cast"] = ("(cast System.Int64 x)", "{0}", "7"),
        ["when-macro"] = ("(when x x)", "{0}", "7")
    };

    private Evaluator _evaluator = null!;
    private SExprBase _run = null!;

    [ParamsSource(nameof(Names))] public string Form = "";

    public static IEnumerable<string> Names => Cases.Keys;

    [GlobalSetup]
    public void Setup()
    {
        _evaluator = new Evaluator();
        var (code, check, expected) = Cases[Form];
        Expect.Value(_evaluator, $"(let (x 7) {string.Format(check, code)})", expected);
        _run = Repeated.Define(_evaluator, code);
        Expect.Result(_evaluator.Eval(_run), "7");
    }

    [Benchmark(OperationsPerInvoke = Repeated.Operations)] public SExprBase Run() => _evaluator.Eval(_run);
}

/// <summary>Loops. The reported time and allocation are for one turn.</summary>
[MemoryDiagnoser]
public class EvalLoopBenchmarks
{
    private const int Turns = 10_000;

    private static readonly Dictionary<string, (string Definition, string Expected)> Cases = new()
    {
        ["self-tail-call"] = ("(define (run n) (if (= n 0) 0 (run (- n 1))))", "0"),
        ["mutual-tail-call"] = ("""
            (define (run n) (if (= n 0) 0 (other (- n 1))))
            (define (other n) (if (= n 0) 0 (run (- n 1))))
            """, "0"),
        ["tail-call-through-forms"] = (
            "(define (run n) (cond (= n 0) 0 :else (let (m (- n 1)) (do (and true (or false (run m)))))))", "0"),
        ["while"] = ("(define (run n) (let (i 0) (while (< i n) (set! i (+ i 1))) i))", "10000"),
        ["dotimes"] = ("(define (run n) (let (s 0) (dotimes (i n) (set! s (+ s 1))) s))", "10000"),
        // Not a tail call, so each turn nests: a thousand deep, again and again until there have been n turns.
        ["deep-recursion"] = ("""
            (define (down k) (if (= k 0) 0 (+ 1 (down (- k 1)))))
            (define (run n) (let (depth 0) (dotimes (i (/ n 1000)) (set! depth (down 1000))) depth))
            """, "1000")
    };

    private Evaluator _evaluator = null!;
    private SExprBase _run = null!;

    [ParamsSource(nameof(Names))] public string Loop = "";

    public static IEnumerable<string> Names => Cases.Keys;

    [GlobalSetup]
    public void Setup()
    {
        _evaluator = new Evaluator();
        var (definition, expected) = Cases[Loop];
        _evaluator.EvalAll(definition);
        _run = Parser.Parse($"(run {Turns})");
        Expect.Result(_evaluator.Eval(_run), expected);
    }

    [Benchmark(OperationsPerInvoke = Turns)] public SExprBase Run() => _evaluator.Eval(_run);
}

/// <summary>
/// A macro call that has not been expanded before, and one that has. An expansion is kept against the call, so a cold
/// one is given a copy of the call each time, which adds the little that the copy costs.
/// </summary>
[MemoryDiagnoser]
public class EvalMacroBenchmarks
{
    private static readonly Dictionary<string, (string Call, string Expected)> Cases = new()
    {
        ["when"] = ("(when true 1)", "1"),
        ["thread-three-steps"] = ("(-> 10 (- 1) (- 2) (- 3))", "4"),
        ["user-quasiquote"] = ("(swap-args - 1 10)", "9"),
        ["dotimes"] = ("(dotimes (i 0 2) i)", "2")
    };

    private Evaluator _evaluator = null!;
    private List _call = null!;

    [ParamsSource(nameof(Names))] public string Macro = "";

    public static IEnumerable<string> Names => Cases.Keys;

    [GlobalSetup]
    public void Setup()
    {
        _evaluator = new Evaluator();
        _evaluator.EvalAll("(defmacro swap-args (f a b) `(,f ,b ,a))");
        var (call, expected) = Cases[Macro];
        _call = (List)Parser.Parse(call);
        Expect.Result(Cold(), expected);
        Expect.Result(Cached(), expected);
    }

    [Benchmark] public SExprBase Cold() => _evaluator.Eval(new List([.. _call]));
    [Benchmark] public SExprBase Cached() => _evaluator.Eval(_call);
}

/// <summary>Making an evaluator, which loads the core library, and disposing of it.</summary>
[MemoryDiagnoser]
public class EvalStartupBenchmarks
{
    [GlobalSetup]
    public void Setup() => Expect.Result(NewAndRun(), "55");

    [Benchmark]
    public void New()
    {
        using var evaluator = new Evaluator();
    }

    [Benchmark]
    public SExprBase NewAndRun()
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll("(define (sum coll) (reduce + 0 coll)) (sum (range 1 11))");
    }
}

/// <summary>
/// Code that awaits, which is evaluated by a second walk with its own handling of the special forms. The task awaited is
/// already complete, so this is the cost of that walk and not of the thread pool. The reported time and allocation are for
/// one evaluation of the expression.
/// </summary>
[MemoryDiagnoser]
public class EvalAsyncBenchmarks
{
    private static readonly Dictionary<string, string> Cases = new()
    {
        ["await"] = "(await done)",
        ["if"] = "(if x (await done) x)",
        ["cond"] = "(cond x (await done))",
        ["and"] = "(and x (await done))",
        ["or"] = "(or (await done) x)",
        ["do"] = "(do x (await done))",
        ["let"] = "(let (y (await done)) y)",
        ["try"] = "(try (await done) (finally x))",
        ["async-call"] = "(await (seven))",
        // No await in it, so the async function hands it to the ordinary walk.
        ["no-await"] = "(if x x x)"
    };

    private Evaluator _evaluator = null!;
    private SExprBase _run = null!;

    [ParamsSource(nameof(Names))] public string Form = "";

    public static IEnumerable<string> Names => Cases.Keys;

    [GlobalSetup]
    public void Setup()
    {
        _evaluator = new Evaluator();
        var done = Evaluator.FromDotNet(Task.FromResult(7L));
        _evaluator.Define("done-task", _ => done);
        _evaluator.EvalAll("(define done (done-task)) (define-async (seven) 7)");
        var code = Cases[Form];
        Expect.Value(_evaluator, $"(define-async (check x) {code}) (.Result (check 7))", "7");
        _run = Repeated.Define(_evaluator, code, async: true);
        Expect.Result(Run(), "7");
    }

    [Benchmark(OperationsPerInvoke = Repeated.Operations)]
    public SExprBase Run()
    {
        var task = (Task)((DotNetObject)_evaluator.Eval(_run)).Value!;
        return Evaluator.FromDotNet(((Task<object?>)task).GetAwaiter().GetResult());
    }
}
