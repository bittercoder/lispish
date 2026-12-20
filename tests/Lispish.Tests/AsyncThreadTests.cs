using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Lispish.Tests;

/// <summary>Things that give away which thread Lispish code is on, and let a test choose it.</summary>
public static class Threads
{
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> Gates = new();

    // Without RunContinuationsAsynchronously, what awaits a gate carries on inside Open, on the thread that calls it.
    public static Task Gate(string name) => Gates.GetOrAdd(name, _ => new()).Task;
    public static void Open(string name) => Gates.GetOrAdd(name, _ => new()).SetResult();

    public static object? Call(Func<object?> function) => function();

    public static IAsyncDisposable ClosesAt(string name) => new Resource(name);

    private sealed class Resource(string name) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(Gate(name));
    }
}

// Each test starts a function on one thread and opens what it awaits on another. Neither has a synchronization
// context, so where the function carries on is certain.
public class AsyncThreadTests : IDisposable
{
    private const string Setup = "(import Lispish.Tests.Threads :as T)\n";

    private readonly Evaluator _evaluator = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish").FullName;
    private readonly string _gate = Guid.NewGuid().ToString();

    public void Dispose() => Directory.Delete(_folder, true);

    private static void OnNewThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
    }

    private SExprBase Run(string source)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = _evaluator.Eval(expression);
        return result;
    }

    private static Task<object> TaskOf(SExprBase value) =>
        Assert.IsAssignableFrom<Task<object>>(Assert.IsType<DotNetObject>(value).Value);

    // The result of a task that no test should have to wait for.
    private static object Finished(Task<object> task)
    {
        Assert.True(task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    // Starts the task the last expression gives on one thread, and opens its gate on another.
    private object ResumedElsewhere(string source)
    {
        Task<object> task = null!;
        OnNewThread(() => task = TaskOf(Run(Setup + source)));
        Assert.False(task.IsCompleted);
        OnNewThread(() => Threads.Open(_gate));
        return Finished(task);
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void ADelegateCanBeMade_AfterResumingOnAnotherThread() =>
        Assert.Equal(1L, ResumedElsewhere(
            $"(define-async (f) (await (T:Gate \"{_gate}\")) (T:Call (lambda () 1))) (f)"));

    [Fact]
    public void ADelegateCanBeMade_AfterDisposingResumesOnAnotherThread() =>
        Assert.Equal(1L, ResumedElsewhere(
            $"(define-async (f) (using (r (T:ClosesAt \"{_gate}\"))) (T:Call (lambda () 1))) (f)"));

    [Fact]
    public void TheThreadThatResumes_IsLeftAsItWas()
    {
        var current = typeof(Evaluator).GetField("Current", BindingFlags.NonPublic | BindingFlags.Static)!;
        OnNewThread(() => Run(Setup + $"(define-async (f) (await (T:Gate \"{_gate}\")) 1) (define t (f))"));
        OnNewThread(() =>
        {
            Threads.Open(_gate);
            Assert.Null(current.GetValue(null));
        });
    }

    // The path is passed to load by code that has no file, so it is found from the file being evaluated.
    private void DefineCaller() => Run("(define (call f x) (f x))");

    [Fact]
    public void ARelativePath_IsStillFoundFromTheFile_AfterResumingOnAnotherThread()
    {
        DefineCaller();
        Write("sibling.lsp", "42");
        var main = Write("main.lsp",
            $"{Setup}(define-async (f) (await (T:Gate \"{_gate}\")) (call load \"sibling.lsp\")) (define t (f))");

        OnNewThread(() => Run($"(load \"{main}\")"));
        OnNewThread(() => Threads.Open(_gate));

        Assert.Equal(42L, Finished(TaskOf(Run("t"))));
    }

    [Fact]
    public void ResumingInsideAnotherFile_KeepsEachToItsOwnFolder()
    {
        DefineCaller();
        Directory.CreateDirectory(Path.Combine(_folder, "one"));
        Directory.CreateDirectory(Path.Combine(_folder, "two"));
        Write("one/sibling.lsp", "1");
        Write("two/sibling.lsp", "2");
        var one = Write("one/main.lsp",
            $"{Setup}(define-async (f) (await (T:Gate \"{_gate}\")) (call load \"sibling.lsp\")) (define t (f))");
        var two = Write("two/main.lsp",
            $"{Setup}(define (g) (T:Open \"{_gate}\") (call load \"sibling.lsp\")) (g)");

        OnNewThread(() => Run($"(load \"{one}\")"));
        SExprBase second = null!;
        OnNewThread(() => second = Run($"(load \"{two}\")"));

        Assert.Equal("2", second.ToSyntax());
        Assert.Equal(1L, Finished(TaskOf(Run("t"))));
    }

    [Fact]
    public void ResumingInsideAMacroExpansion_DoesNotPlaceTemplatesAtTheMacroCall()
    {
        Run(Setup + $"(define-async (f) (await (T:Gate \"{_gate}\"))\n`(here)) (define t (f))");

        OnNewThread(() => Run($"(defmacro open () (T:Open \"{_gate}\") nil)\n\n\n\n(open)"));

        var made = Assert.IsType<List>(Finished(TaskOf(Run("t"))));
        Assert.Equal(3, made.Position.Line);
    }

    [Fact]
    public void AnErrorAfterResumingOnAnotherThread_SaysWhereItWas()
    {
        var error = Assert.Throws<EvalException>(() => ResumedElsewhere(
            $"(define-async (f) (await (T:Gate \"{_gate}\"))\n  (first 1)) (f)"));

        Assert.Equal(3, error.Position.Line);
    }

    [Fact]
    public void TheCallDepth_IsNotCarriedAcrossThreads()
    {
        using var evaluator = new Evaluator { MaxCallDepth = 20 };
        Task<object> task = null!;
        SExprBase Evaluate(string source) =>
            Parser.ParseAll(source).Aggregate((SExprBase)NilValue.Instance, (_, e) => evaluator.Eval(e));

        // Started and resumed with calls already on the stack, then as many calls as are allowed.
        OnNewThread(() => task = TaskOf(Evaluate(Setup +
            "(define (down n) (if (= n 0) 0 (+ 0 (down (- n 1)))))" +
            $"(define-async (f) (await (T:Gate \"{_gate}\")) (down 18))" +
            "(define (deep n) (if (= n 0) (f) (let (t (deep (- n 1))) t))) (deep 10)")));
        OnNewThread(() =>
        {
            Threads.Open(_gate);
            Assert.Equal("0", Evaluate("(down 19)").ToSyntax());
        });
        Assert.Equal(0L, Finished(task));
    }
}
