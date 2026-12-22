using System.Diagnostics;

namespace Lispish.Tests;

/// <summary>
/// An exception that leaves a deep recursion through try forms that do not handle it must not be thrown again by each
/// one, as .NET walks the rest of the stack on every throw, which makes the whole thing quadratic.
/// </summary>
public class UnwindingTests
{
    [Theory]
    [InlineData("(finally (set! ran (+ ran 1)))", 3000)]
    [InlineData("(catch System.ArgumentException e 1) (finally (set! ran (+ ran 1)))", 3000)]
    public void AnExceptionPassesTryFormsThatDoNotHandleItQuickly(string clauses, int depth)
    {
        Exception? failure = null;
        string? result = null;
        var time = new Stopwatch();
        var thread = new Thread(() =>
        {
            try
            {
                using var evaluator = new Evaluator();
                evaluator.EvalAll($"""
                    (define ran 0)
                    (define (down n)
                      (if (= n 0)
                          (throw (new System.InvalidOperationException "x"))
                          (try (down (- n 1)) {clauses})))
                    """);
                time.Start();
                result = evaluator.EvalAll(
                    $"(try (down {depth}) (catch System.InvalidOperationException e (list (.Message e) ran)))").ToSyntax();
                time.Stop();
            }
            catch (Exception e)
            {
                failure = e;
            }
        }, 64 * 1024 * 1024);
        thread.Start();
        thread.Join();

        Assert.Null(failure);
        Assert.Equal($"(\"x\" {depth})", result);
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(2), $"took {time.Elapsed}");
    }
}
