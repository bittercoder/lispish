using System.Runtime.CompilerServices;
using Lispish.Web;

namespace Lispish.Web.Tests;

public class WebEvaluatorLeakTests
{
    [Fact]
    public void ADiscardedWebEvaluatorIsFreed()
    {
        var made = Discard();
        for (var i = 0; i < 10 && made.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Thread.Sleep(20);
        }

        Assert.False(made.IsAlive);
    }

    // Not inlined, so that nothing in the caller's frame keeps the evaluator alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Discard()
    {
        var evaluator = LispishWeb.NewEvaluator();
        evaluator.EvalAll("(configure-services (lambda (services) nil))");
        return new WeakReference(evaluator);
    }
}
