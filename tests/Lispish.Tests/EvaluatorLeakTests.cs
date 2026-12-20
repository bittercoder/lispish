using System.Runtime.CompilerServices;

namespace Lispish.Tests;

/// <summary>An evaluator that is no longer used can be collected, with everything it holds.</summary>
[Collection(RunsAloneCollection.Name)]
public class EvaluatorLeakTests
{
    [Theory]
    [InlineData("(+ 1 2)")]
    [InlineData("(define twice (lambda (x) (* 2 x))) (when true (-> 3 twice inc))")]
    [InlineData("(map inc (filter even? (range 10)))")]
    public void ADiscardedEvaluatorIsFreed(string code) => AssertFreed(() => Discard(code, stop: false));

    [Fact]
    public void ADiscardedEvaluatorThatRanProcessesIsFreed() => AssertFreed(() => Discard(
        "(define p (spawn (async-lambda () (receive :go nil)))) (send p :go) (define q (spawn (async-lambda () (receive :never nil))))", stop: true));

    // Not inlined, so that nothing in the caller's frame keeps the evaluator alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Discard(string code, bool stop)
    {
        var evaluator = new Evaluator();
        foreach (var form in Parser.ParseAll(code)) evaluator.Eval(form);
        if (stop) evaluator.StopProcesses();
        return new WeakReference(evaluator);
    }

    private static void AssertFreed(Func<WeakReference> make)
    {
        var made = Enumerable.Range(0, 5).Select(_ => make()).ToList();
        for (var i = 0; i < 10 && made.Any(r => r.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Thread.Sleep(20);
        }

        Assert.Equal(0, made.Count(r => r.IsAlive));
    }
}
