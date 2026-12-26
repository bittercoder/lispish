using Lispish;

namespace Lispish.Tests;

public class LookupAllocationTests
{
    // Allocations of the current thread, the least of several runs so that one-off work is left out.
    private static long Allocated(Evaluator evaluator, SExprBase code)
    {
        var least = long.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) evaluator.Eval(code);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }

    [Theory]
    [InlineData("(:a m)")]
    [InlineData("(m :a)")]
    [InlineData("(s 1)")]
    [InlineData("(v 0)")]
    public void ALookupAllocatesNoMoreThanABuiltInCall(string call)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define m {:a 1}) (define s #{1}) (define v #(1))");

        var builtin = Allocated(evaluator, Parser.Parse("(vector? m)"));

        Assert.InRange(Allocated(evaluator, Parser.Parse(call)), 0, builtin);
    }
}
