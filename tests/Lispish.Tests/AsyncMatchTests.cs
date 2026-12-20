using Lispish;

namespace Lispish.Tests;

/// <summary>An await in a clause of a match, which a clause that names the fields of a case puts inside a function.</summary>
public class AsyncMatchTests
{
    private const string Setup = """
        (defunion shape (circle radius) (rect width height) (dot))
        (define-async (later x) (await (System.Threading.Tasks.Task:Delay 1)) x)
        """;

    private static async Task<string> Run(string source)
    {
        using var evaluator = new Evaluator();
        return (await evaluator.EvalAllAsync(Setup + "\n" + source).WaitAsync(TimeSpan.FromSeconds(30))).ToSyntax();
    }

    [Fact]
    public async Task AwaitInTheBodyOfAClauseThatBindsFields() =>
        Assert.Equal("7", await Run("""
            (define-async (f s) (match s (circle r) (+ 1 (await (later r))) (rect w h) 0 (dot) 0))
            (await (f (circle 6)))
            """));

    [Fact]
    public async Task AwaitInALaterClauseWhenAnEarlierOneDoesNotFit() =>
        Assert.Equal("12", await Run("""
            (define-async (f s) (match s (circle r) 0 (rect w h) (* (await (later w)) h) (dot) 0))
            (await (f (rect 3 4)))
            """));

    [Fact]
    public async Task AwaitInAGuard() =>
        Assert.Equal(":big", await Run("""
            (define-async (f s)
              (match s
                (circle r) :when (> (await (later r)) 10) :big
                (circle r) :small
                :else :other))
            (await (f (circle 11)))
            """));

    [Fact]
    public async Task AGuardThatAwaitsCanFailIntoTheNextClause() =>
        Assert.Equal(":small", await Run("""
            (define-async (f s)
              (match s
                (circle r) :when (> (await (later r)) 10) :big
                (circle r) :small
                :else :other))
            (await (f (circle 2)))
            """));

    [Fact]
    public async Task AwaitInTheElseClause() =>
        Assert.Equal("5", await Run("""
            (define-async (f s) (match s (circle r) 0 :else (await (later 5))))
            (await (f (dot)))
            """));

    [Fact]
    public async Task AMatchWithAnAwaitInTailPositionLoopsWithoutGrowingTheStack() =>
        Assert.Equal("30000", await Run("""
            (define-async (tick n s)
              (match s
                (circle r) (if (= n 30000) n (await (tick (+ n 1) s)))
                (rect w h) 0
                (dot) 0))
            (await (tick 0 (circle 1)))
            """));

    [Fact]
    public async Task AMatchWithNoAwaitIsAsBeforeInAnAsyncFunction() =>
        Assert.Equal("3", await Run("""
            (define-async (f s) (await (later (match s (circle r) r (rect w h) 0 (dot) 0))))
            (await (f (circle 3)))
            """));
}
