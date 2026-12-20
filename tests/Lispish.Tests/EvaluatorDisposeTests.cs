namespace Lispish.Tests;

/// <summary>A disposed evaluator runs no more code, and nothing in .NET calls into it.</summary>
[Collection(RunsAloneCollection.Name)]
public class EvaluatorDisposeTests
{
    [Fact]
    public async Task ADisposedEvaluatorRunsNoMoreCode()
    {
        var evaluator = new Evaluator();
        var function = evaluator.EvalAll("(define f (lambda () 1)) f");
        evaluator.Dispose();

        Assert.Throws<ObjectDisposedException>(() => evaluator.EvalAll("(f)"));
        Assert.Throws<ObjectDisposedException>(() => evaluator.Eval(Parser.Parse("1")));
        Assert.Throws<ObjectDisposedException>(() => evaluator.Call(function));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => evaluator.EvalAsync(Parser.Parse("1")));
    }

    [Fact]
    public void DisposingTwiceDoesNothingMore()
    {
        var evaluator = new Evaluator();
        evaluator.Dispose();
        evaluator.Dispose();
    }

    [Fact]
    public void DisposingEndsProcesses()
    {
        var evaluator = new Evaluator { ProcessThreads = 1 };
        evaluator.EvalAll("(define p (spawn (async-lambda () (receive :never nil))))");
        Assert.True(evaluator.HasLiveProcesses);
        evaluator.Dispose();

        Assert.False(evaluator.HasLiveProcesses);
    }
}
