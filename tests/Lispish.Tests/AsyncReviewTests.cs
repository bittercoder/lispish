namespace Lispish.Tests;

// Faults found in review of async and await.
public partial class AsyncTests
{
    private const string Resource = """
        (define log (new System.Collections.Generic.List<System.String>))
        (define (make n) (new Lispish.Tests.AsyncDisposed log n))
        (define (note x) (.Add log x))

        """;

    [Theory]
    [InlineData("(doseq (x '(1 2)) (using (a (make \"a\")) (note \"b\")))", "(\"b\" \"a\" \"b\" \"a\")")]
    [InlineData("(dotimes (i 2) (using (a (make \"a\")) (note \"b\")))", "(\"b\" \"a\" \"b\" \"a\")")]
    [InlineData("(doseq (x '(1)) (dotimes (i 1) (using (a (make \"a\")) (note \"b\"))))", "(\"b\" \"a\")")]
    public async Task ALoopWithAUsingAndNoAwait_DisposesAsynchronously(string body, string expected)
    {
        Assert.Equal(expected, await Eval($"{Resource}(define-async (f) {body} {Logged}) (f)"));
        Assert.Equal(expected, await Eval($"""
            {Resource}(defclass T (method M (this) System.Threading.Tasks.Task<object> {body} {Logged}))
            (define-async (f) (await (.M (new T)))) (f)
            """));
    }

    [Theory]
    [InlineData("System.Threading.Tasks.Task<int>", "(using (a (make \"a\")) 1)", "1")]
    [InlineData("System.Threading.Tasks.Task<int>", "(using (a (make \"a\")) (A:Later 2))", "2")]
    [InlineData("System.Threading.Tasks.Task", "(using (a (make \"a\")) (A:Nothing))", "nil")]
    [InlineData("System.Threading.Tasks.ValueTask<int>", "(using (a (make \"a\")) (A:Value 3))", "3")]
    public async Task AMethodWithAUsingAndNoAwait_GivesTheSameResult(string returns, string body, string expected) =>
        Assert.Equal(expected, await Eval(
            $"{Resource}(defclass T (method M (this) {returns} {body})) (define-async (f) (await (.M (new T)))) (f)"));

    [Fact]
    public void ALoopWithAUsing_OutsideAnAsyncFunction_IsStillSynchronous()
    {
        using var own = new Evaluator();
        Assert.Equal("1", Run(own, Resource + """
            (define (plain n) (new Lispish.Tests.Disposed log n))
            (define (f) (doseq (x '(1)) (using (a (plain "a")) (note "b"))))
            (defclass T (method M (this) void (doseq (x '(1)) (using (a (plain "a")) nil))))
            (define-async (g) (define h (lambda () (f))) (h))
            (g)
            (.M (new T))
            (dotimes (i 1) (using (a (plain "a")) nil))
            1
            """).ToSyntax());
    }

    [Theory]
    [InlineData("doseq (x '(1))")]
    [InlineData("dotimes (i 1)")]
    public async Task ALoopThatLoadsAFileThatAwaits_CanBeSuspended(string loop)
    {
        using var folder = new ScriptFolder();
        var file = folder.Write("a.lsp", "(await (Lispish.Tests.Awaitables:Nothing))").Replace("\\", "\\\\");

        using var own = new Evaluator();
        await own.EvalAllAsync($"({loop} (load \"{file}\"))");
    }

    [Fact]
    public async Task ATaskWhoseResultIsOfAPrivateType_GivesItsResult() =>
        Assert.Equal("\"hidden\"", await Eval("(define-async (f) (.ToString (await (Lispish.Tests.Hidden:Give)))) (f)"));

    [Fact]
    public async Task AnAsyncMethodThatGivesADelegate_CanBeCalledFromDotNet()
    {
        using var evaluator = new Evaluator();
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

        using var evaluator = new Evaluator();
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

        using var own = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(() =>
            own.EvalAllAsync($"(require \"{file}\")").WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Contains("circular reference", error.Detail);
    }

    [Fact]
    public async Task WhatWaitsForAFile_DoesNotCarryOnInsideTheLoadOfIt()
    {
        using var folder = new ScriptFolder();
        var gate = Guid.NewGuid().ToString();
        var file = folder.Write("a.lsp", $"(await (Lispish.Tests.Threads:Gate \"{gate}\"))").Replace("\\", "\\\\");
        using var evaluator = new Evaluator();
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
    [InlineData("(define (mk x) `(await ,x)) (defmacro w (x) (mk x)) (w (System.Threading.Tasks.Task:FromResult 1))")]
    [InlineData("(define (mk x) `(await ,x)) (do (defmacro w (x) (mk x)) (w (System.Threading.Tasks.Task:FromResult 1)))")]
    [InlineData("(do (defmacro w (x) `(await ,x)) (w (System.Threading.Tasks.Task:FromResult 1)))")]
    [InlineData("(let (y 1) (defmacro w () `(await (System.Threading.Tasks.Task:FromResult ,y))) (w))")]
    public async Task AMacroThatMakesAnAwait_WorksAtTheTopLevel(string source)
    {
        using var own = new Evaluator();
        Assert.Equal("1", Run(own, source).ToSyntax());
        using var own2 = new Evaluator();
        Assert.Equal("1", (await own2.EvalAllAsync(source)).ToSyntax());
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
