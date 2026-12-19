namespace Lispish.Tests;

public partial class AsyncTests
{
    [Fact]
    public async Task DelayAsync_WaitsTheGivenMilliseconds() =>
        Assert.Equal("true", await Eval(
            "(define-async (f) (let (t (System.Diagnostics.Stopwatch:StartNew)) (delay-async 80) (>= (.ElapsedMilliseconds t) 70))) (f)"));

    [Fact]
    public async Task DelayAsync_LetsALoopAwaitWithoutAnExplicitAwait() =>
        Assert.Equal("3", await Eval(
            "(define-async (f) (let (n 0) (dotimes (i 3) (delay-async 1) (set! n (+ n 1))) n)) (f)"));
}
