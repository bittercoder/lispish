using System.Runtime.Loader;
using Lispish;

namespace Lispish.Tests;

// Evaluators on several threads share what is kept of types and methods, and must each get what they would alone.
// It runs alone, as it loads copies of this assembly, which other tests would find beside the real types.
[Collection(RunsAloneCollection.Name)]
public class DotNetCacheThreadTests
{
    private const string Program = """
        (defn sizes [] (list (.Length (System.BitConverter:GetBytes 1))
                             (.Length (System.BitConverter:GetBytes true))
                             (.Length (System.BitConverter:GetBytes (cast System.Int16 1)))
                             (.Length (System.BitConverter:GetBytes 2.5))
                             (System.Numerics.BitOperations:LeadingZeroCount 8589934592)
                             (System.Numerics.BitOperations:LeadingZeroCount 1)))
        (defn dates [] (.ToString (+ (System.DateTime:Parse "2020-01-01") (System.TimeSpan:FromDays 1)) "yyyy-MM-dd"))
        (defn collections [] (.Count (new System.Collections.Generic.List<int> (list 1 2 3))))
        (list (sizes) (dates) (collections) System.String:Empty)
        """;

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Fact]
    public void EvaluatorsOnManyThreadsGiveTheAnswerOfOne()
    {
        var expected = Run(Program);
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var start = new ManualResetEventSlim();
        var workers = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
        {
            start.Wait();
            for (var i = 0; i < 50; i++)
            {
                try
                {
                    var answer = Run(Program);
                    if (answer != expected) wrong.Add(answer);
                }
                catch (Exception e)
                {
                    wrong.Add(e.Message);
                }
            }
        })).ToList();
        // Another thread looks for types that are not there, which fills and then checks the misses.
        var seeker = new Thread(() =>
        {
            start.Wait();
            for (var i = 0; i < 200; i++)
                try { Run($"(new No.Such.Type{i % 7})"); }
                catch (EvalException) { }
        });
        workers.Add(seeker);
        workers.ForEach(t => t.Start());
        start.Set();
        workers.ForEach(t => t.Join());
        Assert.Empty(wrong);
    }

    private static void Race(int workers, Action<int, Action<string>> work, Action? alongside = null)
    {
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var start = new ManualResetEventSlim();
        var threads = Enumerable.Range(0, workers).Select(n => new Thread(() =>
        {
            start.Wait();
            try { work(n, wrong.Add); }
            catch (Exception e) { wrong.Add(e.Message); }
        })).ToList();
        if (alongside is not null)
            threads.Add(new Thread(() =>
            {
                start.Wait();
                try { alongside(); }
                catch (Exception e) { wrong.Add(e.Message); }
            }));
        threads.ForEach(t => t.Start());
        start.Set();
        threads.ForEach(t => t.Join());
        Assert.Empty(wrong);
    }

    // Each load raises the event that clears what was kept of the types that were not found, as the cached lookups run.
    [Fact]
    public void AssembliesLoadingWhileEvaluatorsRunChangeNoAnswer()
    {
        var expected = Run(Program);
        var path = typeof(DotNetCacheThreadTests).Assembly.Location;
        Race(6, (_, wrong) =>
        {
            for (var i = 0; i < 60; i++)
                if (Run(Program) is var answer && answer != expected) wrong(answer);
        }, () =>
        {
            for (var i = 0; i < 40; i++)
            {
                var context = new AssemblyLoadContext($"load{i}", isCollectible: true);
                context.LoadFromAssemblyPath(path);
                try { Run($"(new No.Such.Type{i % 5})"); }
                catch (EvalException) { }
                context.Unload();
            }
        });
        CollectTheCopies();
    }

    // Until the contexts are collected, a later test finds two of each type here, and calls them ambiguous.
    private static void CollectTheCopies()
    {
        var name = typeof(DotNetCacheThreadTests).Assembly.FullName;
        bool Copies() => AppDomain.CurrentDomain.GetAssemblies().Count(a => a.FullName == name) > 1;
        for (var i = 0; i < 50 && Copies(); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(Copies());
    }

    // Classes defined at the same time, each by its own evaluator, are each their own type.
    [Fact]
    public void ClassesDefinedOnManyThreadsStayApart() => Race(8, (n, wrong) =>
    {
        for (var i = 0; i < 20; i++)
        {
            var answer = Run($"""
                (defclass T (method M [this (x int)] int (+ x {n})))
                (list (.M (new T) 1) (.M (new T) 2) (.Count (new System.Collections.Generic.List<int> (list 1 2))))
                """);
            if (answer != $"({1 + n} {2 + n} 2)") wrong($"thread {n}: {answer}");
        }
    });
}
