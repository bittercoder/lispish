using System.Collections.Concurrent;

namespace Lispish.Tests;

/// <summary>
/// Calls every built-in function and macro with values of the wrong kinds. Whatever happens must be a Lispish error:
/// a .NET exception that gets out, or .NET's own words about a failed cast, is a bug.
/// </summary>
[TestClass(DisableParallelization = true)]
public class WrongArgumentSweepTests
{
    // These end the process, wait, or write outside it, or read the console.
    private static readonly HashSet<string> Skipped =
    [
        "exit", "sleep", "delay-async", "timeout", "<!", ">!", "<!!", ">!!", "receive", "select", "doseq-chan", "serve",
        "call", "stop-server", "flow/run", "flow/wait", "write-file", "spit", "save", "load", "require", "read-line",
        "f/write-csv", "f/write-json", "f/write-jsonl", "f/write-parquet", "while", "dotimes"
    ];

    private static readonly string[] Values =
    [
        "nil", "5", "-1", "1.5", "\"x\"", ":k", "#\\c", "true", "'sym", "'()", "(list 1 2)", "#(1 2)", "{:a 1}",
        "#{1}", "(lambda (x) x)", "(lambda () nil)", "(atom 1)", "(closed)", "(new System.Object)", "(thing 1)",
        "0", "100000000000000000000", "1/2", "(list :a)", "(list (list 1))", "(hash-map :kind :running-flow)",
        "(hash-map :kind :flow-graph)"
    ];

    // Pieces of code, for special forms and macros, which read their arguments rather than evaluate them.
    private static readonly string[] Shapes =
    [
        "nil", "5", "\"x\"", ":k", "x", "()", "(x)", "(x 1)", "((x 1))", "((x))", "(1 x)", "#(1)",
        "#(x)", "{:a 1}", "'x", "(f)", "(catch)", "(finally)", "(init)", "(:k)", "(nil nil)", "(x (y))", "((f (x)))",
        "&", ":when", "(x :k 1)", "(throw 1)", ",x", "`x", "x:y", ".Length"
    ];

    private const string Setup = """
        (require lispish.frames :as f)
        (defrecord thing (a))
        (define (closed) (let (c (chan 1)) (close! c) c))
        """;

    [Fact]
    public async Task Every_built_in_given_the_wrong_kind_of_value_raises_a_Lispish_error()
    {
        var failures = new ConcurrentDictionary<string, string>();
        using var names = new Evaluator();
        names.EvalAll(Setup);
        var functions = Functions(names).ToList();
        Assert.True(functions.Count > 300, $"only {functions.Count} functions were found");

        var options = new ParallelOptions { MaxDegreeOfParallelism = System.Environment.ProcessorCount };
        // What the calls print is of no interest.
        var console = Console.Out;
        Console.SetOut(TextWriter.Null);
        await Parallel.ForEachAsync(functions, options, async (name, token) =>
        {
            var sweep = Task.Run(() => Sweep(name, failures), token);
            if (await Task.WhenAny(sweep, Task.Delay(TimeSpan.FromSeconds(60), token)) != sweep)
                failures.TryAdd($"{name}: did not finish", "");
        });

        Console.SetOut(console);
        Assert.Equal("", string.Join("\n", failures.OrderBy(f => f.Key).Select(f => $"{f.Key}  {f.Value}")));
    }

    private static IEnumerable<string> Functions(Evaluator evaluator)
    {
        var global = evaluator.GlobalScope.Bindings()
            .Where(b => b.Value is BuiltinFunction or ClosureValue or GenericFunction or MacroValue)
            .Select(b => b.Name);
        global = global.Concat(Evaluator.SpecialForms);
        Assert.True(evaluator.GlobalScope.TryLookupModuleAlias("f", out var frames));
        return global.Concat(frames.Exports.Keys.Select(n => $"f/{n}"))
            .Where(n => !n.Contains('%') && !Skipped.Contains(n)).Distinct().Order();
    }

    private static IEnumerable<string> Forms(string name)
    {
        yield return $"({name})";
        foreach (var a in Shapes)
        {
            yield return $"({name} {a})";
            foreach (var b in Shapes)
            {
                yield return $"({name} {a} {b})";
                yield return $"({name} x {a} {b})";
                yield return $"({name} {a} {b} 1)";
                yield return $"({name} x {a} {b} {b})";
            }
        }
    }

    private static IEnumerable<string> Calls(string name)
    {
        yield return $"({name})";
        foreach (var a in Values)
        {
            yield return $"({name} {a})";
            foreach (var b in Values) yield return $"({name} {a} {b})";
            yield return $"({name} {a} {a} {a})";
            yield return $"({name} (lambda (x) x) {a} {a})";
            yield return $"({name} (atom 1) {a})";
            yield return $"({name} :k {a})";
            yield return $"({name} {a} :k {a})";
        }
    }

    private static void Sweep(string name, ConcurrentDictionary<string, string> failures)
    {
        using var evaluator = new Evaluator { ProcessCrashed = (_, _) => { }, UnhandledAsyncError = _ => { } };
        evaluator.EvalAll(Setup);
        var reads = Evaluator.SpecialForms.Contains(name)
            || evaluator.GlobalScope.Bindings().Any(b => b.Name == name && b.Value is MacroValue);
        foreach (var call in reads ? Calls(name).Concat(Forms(name)) : Calls(name))
        {
            try
            {
                // Parsed apart, so that thousands of calls don't push other tests' text out of what is kept.
                Use(evaluator.Eval(Parser.Parse(call)));
            }
            catch (Exception error)
            {
                if (Fault(error) is { } fault) failures.TryAdd($"{name}: {fault.Kind}", $"{call}  {fault.Said}");
            }
        }
    }

    // A result that does its work later is made to do some of it: a lazy sequence is read, and a task is waited for.
    private static void Use(SExprBase value)
    {
        if (value is DotNetObject { Value: Task task })
        {
            if (Task.WaitAny([task], TimeSpan.FromMilliseconds(20)) == 0) task.GetAwaiter().GetResult();
        }
        else if (value is LazySeq)
        {
            var rest = (ISequence)value;
            for (var i = 0; i < 3 && rest.TryUncons(out _, out var next); i++) rest = next;
        }
    }

    private static (string Kind, string Said)? Fault(Exception error)
    {
        if (error is not (EvalException or ParseException)) return (error.GetType().Name, error.Message);
        var said = DiagnosticRenderer.Render(error);
        for (var cause = error.InnerException; cause is not null; cause = cause.InnerException)
            if (cause is InvalidCastException or NullReferenceException or IndexOutOfRangeException or KeyNotFoundException)
                return (cause.GetType().Name, said.ReplaceLineEndings(" "));
        string[] leaks = ["Unable to cast", "Lispish.", "Object reference", "   at ", "LispishDefined", "%"];
        return leaks.FirstOrDefault(said.Contains) is { } leak
            ? ($"says {leak.Trim()}", said.ReplaceLineEndings(" "))
            : null;
    }
}
