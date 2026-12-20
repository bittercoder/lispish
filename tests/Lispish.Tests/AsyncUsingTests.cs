namespace Lispish.Tests;

public sealed class AsyncDisposed(System.Collections.Generic.List<string> log, string name) : IAsyncDisposable
{
    public string Name => name;

    public async ValueTask DisposeAsync()
    {
        await Task.Yield();
        log.Add(name);
    }
}

public sealed class BothDisposed(System.Collections.Generic.List<string> log) : IDisposable, IAsyncDisposable
{
    public void Dispose() => log.Add("sync");

    public ValueTask DisposeAsync()
    {
        log.Add("async");
        return ValueTask.CompletedTask;
    }
}

public sealed class BadlyDisposed : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await Task.Yield();
        throw new InvalidOperationException("stuck");
    }
}

public partial class AsyncTests
{
    private const string Resources = """
        (define (make n) (new Lispish.Tests.AsyncDisposed log n))
        (define (plain n) (new Lispish.Tests.Disposed log n))

        """;

    [Theory]
    [InlineData("(using (a (plain \"a\")) (note (await (later \"body\"))))", "(\"body\" \"a\")")]
    [InlineData("(using (a (make \"a\") b (plain \"b\")) (note (.Name a)))", "(\"a\" \"b\" \"a\")")]
    [InlineData("(using (a (await (later (make \"a\")))) (note \"body\"))", "(\"body\" \"a\")")]
    [InlineData("(using (a (new Lispish.Tests.BothDisposed log)) (note \"body\"))", "(\"body\" \"async\")")]
    [InlineData("(using (a nil) (note (await (later \"body\"))))", "(\"body\")")]
    [InlineData("(using () (note (await (later \"body\"))))", "(\"body\")")]
    [InlineData("(try (using (a (make \"a\")) (await (A:Fails))) (catch System.InvalidOperationException e (note \"c\")))",
        "(\"a\" \"c\")")]
    [InlineData("(try (using (a (make \"a\") b (await (A:Fails))) 1) (catch System.Exception e (note \"c\")))",
        "(\"a\" \"c\")")]
    [InlineData("(let (x 1) (when true (using (a (make \"a\")) (note \"body\"))) (note \"after\"))",
        "(\"body\" \"a\" \"after\")")]
    public async Task Using_WorksInAnAsyncFunction(string body, string expected) =>
        Assert.Equal(expected, await Eval($"{Logging}{Resources}(define-async (f) {body} {Logged}) (f)"));

    [Fact]
    public async Task AFailureToDisposeAsync_SaysWhatFailed()
    {
        var error = await Fails("(define-async (f) (using (x (new Lispish.Tests.BadlyDisposed)) 1)) (f)");
        Assert.Equal("using: disposing x failed: stuck", error.Detail);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(define-async (f) (using (a 1) a)) (f)", "using: 1 cannot be disposed")]
    [InlineData("(define-async (f) (using (a) 1)) (f)", "using: a has no value")]
    [InlineData("(using (a (new Lispish.Tests.BadlyDisposed)) 1)",
        "using: a can only be disposed of in define-async or async-lambda")]
    public async Task Using_Errors(string source, string message)
    {
        var error = await Assert.ThrowsAsync<EvalException>(async () =>
        {
            using var own = new Evaluator();
            if (Run(own, source) is DotNetObject { Value: Task task }) await task;
        });
        Assert.Equal(message, error.Detail);
    }
}
