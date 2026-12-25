using BenchmarkDotNet.Attributes;
using Lispish;

// Benchmarks of the evaluator itself: calls, loops, special forms, macros, starting up and awaiting. Every program is
// checked in setup, so that one which has stopped doing what it says is reported as failed rather than timed. How to run
// them, and the figures to compare with, are in evaluator-baseline.md.

/// <summary>Checks of what the programs give.</summary>
internal static class Expect
{
    public static void Result(SExprBase actual, string expected)
    {
        if (actual.ToSyntax() != expected)
            throw new InvalidOperationException($"Benchmark program gave {actual.ToSyntax()}, not {expected}");
    }
}

/// <summary>
/// An expression evaluated a hundred times in the body of a function that calls itself in tail position, with x bound to 7. The
/// reported time and allocation are for one evaluation of the expression, with a hundredth of one turn of the loop.
/// </summary>
internal static class Repeated
{
    public const int Turns = 100;
    public const int Copies = 100;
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
        Expect.Result(_evaluator.EvalAll($"(let (x 7) {code})"), expected);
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
    // Check is an expression to check the form by, in which {0} stands for the form and x is 7.
    private sealed record Case(string Code, string Check = "{0}", string Expected = "7");

    private static readonly Dictionary<string, Case> Cases = new()
    {
        ["none"] = new("x"),
        ["quote"] = new("(quote a)", Expected: "a"),
        ["quasiquote"] = new("`(a ,x)", Expected: "(a 7)"),
        ["if"] = new("(if x x x)"),
        ["cond"] = new("(cond x x)"),
        ["and"] = new("(and x x)"),
        ["or"] = new("(or x x)"),
        ["do"] = new("(do x x)"),
        ["let"] = new("(let (y x) y)"),
        ["lambda"] = new("(lambda () x)", "({0})"),
        ["lazy-seq"] = new("(lazy-seq (list x))", "(first {0})"),
        ["define"] = new("(define y x)", "(do {0} y)"),
        ["set!"] = new("(set! x 7)", "(do {0} x)"),
        ["try"] = new("(try x (finally x))"),
        ["typeof"] = new("(typeof System.Int64)", "(instance? {0} x)", "true"),
        ["cast"] = new("(cast System.Int64 x)"),
        ["when-macro"] = new("(when x x)")
    };

    private Evaluator _evaluator = null!;
    private SExprBase _run = null!;

    [ParamsSource(nameof(Names))] public string Form = "";

    public static IEnumerable<string> Names => System.Environment.GetEnvironmentVariable("FORMS")?.Split(',') ?? [.. Cases.Keys];

    [GlobalSetup]
    public void Setup()
    {
        _evaluator = new Evaluator();
        var (code, check, expected) = Cases[Form];
        Expect.Result(_evaluator.EvalAll($"(let (x 7) {string.Format(check, code)})"), expected);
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
        // Not a tail call, so each turn nests: two hundred deep, again and again until there have been n turns.
        ["deep-recursion"] = ("""
            (define (down k) (if (= k 0) 0 (+ 1 (down (- k 1)))))
            (define (run n) (let (depth 0) (dotimes (i (/ n 200)) (set! depth (down 200))) depth))
            """, "200")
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

    [Benchmark] public SExprBase Cold() => _evaluator.Eval(List.Cons(_call.First, _call.Rest, _call.Position));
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
    // Check is as for the special forms, and always gives 7.
    private sealed record Case(string Code, string Check = "{0}");

    private static readonly Dictionary<string, Case> Cases = new()
    {
        // No form and no await, and what to subtract.
        ["none"] = new("x"),
        ["await"] = new("(await done)"),
        ["if"] = new("(if x (await done) x)"),
        ["cond"] = new("(cond x (await done))"),
        ["and"] = new("(and x (await done))"),
        ["or"] = new("(or (await done) x)"),
        ["do"] = new("(do x (await done))"),
        ["let"] = new("(let (y (await done)) y)"),
        ["try"] = new("(try (await done) (finally x))"),
        ["define"] = new("(define y (await done))", "(do {0} y)"),
        // These have what they await resolved first, and are then run by the ordinary walk.
        ["set!"] = new("(set! x (await done))", "(do {0} x)"),
        ["cast"] = new("(cast System.Int64 (await done))"),
        ["new"] = new("(new System.DateTime (await done))", "(.Ticks {0})"),
        ["async-call"] = new("(await (seven))"),
        // A form with no await in it, so the async function hands it to the ordinary walk.
        ["no-await"] = new("(if x x x)")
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
        var (code, check) = Cases[Form];
        Expect.Result(_evaluator.EvalAll($"(define-async (check x) {string.Format(check, code)}) (.Result (check 7))"), "7");
        _run = Repeated.Define(_evaluator, code, async: true);
        Expect.Result(Run(), "7");
    }

    [Benchmark(OperationsPerInvoke = Repeated.Operations)]
    public SExprBase Run()
    {
        var task = (Task<object?>)((DotNetObject)_evaluator.Eval(_run)).Value!;
        return Evaluator.FromDotNet(task.GetAwaiter().GetResult());
    }
}
