namespace Lispish.Tests;

// Faults found in review of async and await.
public partial class AsyncTests
{
    private const string Resource = """
        (define log (new System.Collections.Generic.List<System.String>))
        (define (make n) (new Lispish.Tests.AsyncDisposed log n))
        (define (note x) (.Add log x))

        """;

    [Fact]
    public async Task ATaskWhoseResultIsOfAPrivateType_GivesItsResult() =>
        Assert.Equal("\"hidden\"", await Eval("(define-async (f) (.ToString (await (Lispish.Tests.Hidden:Give)))) (f)"));

    [Fact]
    public async Task AnAsyncMethodThatGivesADelegate_CanBeCalledFromDotNet()
    {
        var evaluator = new Evaluator();
        var made = Run(evaluator, Setup + """
            (defclass T
              (method M (this) System.Threading.Tasks.Task<System.Func<int,int>>
                (await (A:Nothing)) (lambda (x) (+ x 1)))
              (method N (this) System.Func<int,int> (lambda (x) (+ x 2))))
            (new T)
            """);
        var target = Assert.IsType<DotNetObject>(made).Value;

        // a thread that has never run Lispish
        Task<Func<int, int>> task = null!;
        var caller = new Thread(() => task = (Task<Func<int, int>>)target.GetType().GetMethod("M")!.Invoke(target, null)!);
        caller.Start();
        caller.Join();
        Assert.Equal(2, (await task)(1));
        Assert.Equal(3, ((Func<int, int>)target.GetType().GetMethod("N")!.Invoke(target, null)!)(1));
    }

    [Fact]
    public async Task TwoAsyncCallsThatRequireAFile_AreNotACircle()
    {
        using var folder = new ScriptFolder();
        var file = folder.Write("a.lsp", "(await (Lispish.Tests.Threads:Gate GATE))");
        var gate = Guid.NewGuid().ToString();
        folder.Write("a.lsp", $"(await (Lispish.Tests.Threads:Gate \"{gate}\"))");
        var require = $"(require \"{file.Replace("\\", "\\\\")}\")";

        var evaluator = new Evaluator();
        var first = TaskFrom(evaluator, $"(define-async (f) {require} 1) (f)");
        var second = TaskFrom(evaluator, $"(define-async (g) {require} 2) (g)");
        Threads.Open(gate);

        Assert.Equal(1L, Convert.ToInt64(await first));
        Assert.Equal(2L, Convert.ToInt64(await second));
    }

    [Theory]
    [InlineData("(define-async (h) (require \"a.lsp\")) (await (h))")]
    [InlineData("(define-async (h) (require \"a.lsp\")) (define-async (i) (await (h))) (await (i))")]
    [InlineData("(define-async (h) (await (Lispish.Tests.Awaitables:Nothing)) (require \"a.lsp\")) (await (h))")]
    public async Task AFileThatRequiresItselfThroughAnAsyncFunction_IsACircle(string source)
    {
        using var folder = new ScriptFolder();
        var file = folder.Write("a.lsp", source).Replace("\\", "\\\\");

        var error = await Assert.ThrowsAsync<EvalException>(() =>
            new Evaluator().EvalAllAsync($"(require \"{file}\")").WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("circular reference", error.Detail);
    }

    [Fact]
    public async Task WhatWaitsForAFile_DoesNotCarryOnInsideTheLoadOfIt()
    {
        using var folder = new ScriptFolder();
        var gate = Guid.NewGuid().ToString();
        var file = folder.Write("a.lsp", $"(await (Lispish.Tests.Threads:Gate \"{gate}\"))").Replace("\\", "\\\\");
        var evaluator = new Evaluator();
        var first = evaluator.EvalAllAsync($"(require \"{file}\")");
        var second = evaluator.EvalAllAsync(
            $"(require \"{file}\") System.Environment:CurrentManagedThreadId");

        var opener = new Thread(() => Threads.Open(gate));
        opener.Start();
        opener.Join();

        await first;
        Assert.NotEqual(opener.ManagedThreadId.ToString(), (await second).ToSyntax());
    }

    [Theory]
    [InlineData("async-lambda", "(x)")]
    [InlineData("define-async", "(f x)")]
    public void AsyncForms_AreLaidOutWithTheirParametersOnTheFirstLine(string head, string parameters)
    {
        var output = new StringWriter();
        Repl.Run(new StringReader($"(macroexpand '(do ({head} {parameters} {new string('a', 90)})))\n"), output);

        Assert.Contains($"({head} {parameters}\n", output.ToString());
    }
}

public static class Hidden
{
    private sealed class Secret
    {
        public override string ToString() => "hidden";
    }

    public static Task Give() => Task.FromResult(new Secret());
}
