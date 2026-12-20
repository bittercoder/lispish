using Lispish;

namespace Lispish.Tests;

public class StepLimitTests : IDisposable
{
    private readonly System.Collections.Generic.List<Evaluator> _made = [];

    public void Dispose()
    {
        foreach (var evaluator in _made) evaluator.Dispose();
    }

    private const string Forever = "(define (spin n) (spin (+ n 1)))";

    private Evaluator Limited(long steps)
    {
        var evaluator = new Evaluator();
        evaluator.LimitSteps(steps);
        _made.Add(evaluator);
        return evaluator;
    }

    private static SExprBase Eval(Evaluator evaluator, string source)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result;
    }

    [Fact]
    public void WithNoLimit_ACountedLoopRunsToTheEnd()
    {
        using var evaluator = new Evaluator();
        Assert.Equal("100000", Eval(evaluator, "(define (count n) (if (< n 100000) (count (+ n 1)) n)) (count 0)").ToSyntax());
    }

    [Fact]
    public void ALoopThatNeverEnds_StopsAtTheLimit()
    {
        var evaluator = Limited(10_000);
        Eval(evaluator, Forever);
        Assert.Throws<StepLimitExceeded>(() => Eval(evaluator, "(spin 0)"));
    }

    [Fact]
    public async Task ALoopWithAnAwaitInIt_StopsAtTheLimitToo()
    {
        var evaluator = Limited(10_000);
        Eval(evaluator, "(define-async (spin n) (await System.Threading.Tasks.Task:CompletedTask) (await (spin (+ n 1))))");
        var spinning = Parser.ParseAll("(await (spin 0))")[0];
        var error = await Assert.ThrowsAnyAsync<Exception>(() => evaluator.EvalAsync(spinning));
        Assert.True(StepLimitExceeded.IsIn(error));
    }

    [Fact]
    public void ACatchCannotHandleIt()
    {
        var evaluator = Limited(10_000);
        Eval(evaluator, Forever);
        Assert.Throws<StepLimitExceeded>(() =>
            Eval(evaluator, "(try (spin 0) (catch System.Exception e \"handled\"))"));
    }

    [Fact]
    public void AFinallyStillRuns()
    {
        var evaluator = Limited(10_000);
        Eval(evaluator, Forever + "(define seen (atom false))");
        Assert.Throws<StepLimitExceeded>(() => Eval(evaluator, "(try (spin 0) (finally (reset! seen true)))"));
        Assert.Equal("true", Eval(evaluator, "(deref seen)").ToSyntax());
    }

    [Fact]
    public void WorkThatFitsInTheLimit_IsNotStopped()
    {
        var evaluator = Limited(1_000_000);
        Assert.Equal("1000", Eval(evaluator, "(define (count n) (if (< n 1000) (count (+ n 1)) n)) (count 0)").ToSyntax());
    }

    [Fact]
    public void EachCallToLimitSteps_StartsTheCountAgain()
    {
        var evaluator = Limited(5_000);
        Eval(evaluator, "(define (count n) (if (< n 1000) (count (+ n 1)) n))");
        for (var i = 0; i < 10; i++)
        {
            evaluator.LimitSteps(5_000);
            Assert.Equal("1000", Eval(evaluator, "(count 0)").ToSyntax());
        }
    }

    [Fact]
    public void WithoutALimit_TheLoopCanBeEndedByNothingButTheWork()
    {
        var evaluator = Limited(1_000);
        evaluator.LimitSteps(null);
        Assert.Equal("5000", Eval(evaluator, "(define (count n) (if (< n 5000) (count (+ n 1)) n)) (count 0)").ToSyntax());
    }
}
