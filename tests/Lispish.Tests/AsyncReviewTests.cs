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
