namespace Lispish.Tests;

/// <summary>.NET members that are given functions that give tasks.</summary>
public static class Callers
{
    public static async Task<int> Number(Func<Task<int>> f) => await f() + 1;
    public static async Task<string> Text(Func<int, Task<string>> f) => await f(1) + "!";
    public static async ValueTask<long> Value(Func<ValueTask<long>> f) => await f();
    public static async Task Run(Func<Task> f) => await f();
    public static async ValueTask RunValue(Func<ValueTask> f) => await f();
    public static Task Start(Func<Task<int>> f) => f();
    public static string Which(Action f) => "action";
    public static string Which(Func<Task> f) => "task";
    public static string Best(Action f) => "action";
    public static string Best(Func<Task> f) => "task";
    public static string Best(Func<Task<object>> f) => "task of object";
    public static string Sync(Func<int> f) => "int";
    public static void Fire(Action f) => f();
}

public partial class AsyncTests
{
    private const string Calls = "(import Lispish.Tests.Callers :as C)\n";

    [Theory]
    [InlineData("(C:Number (async-lambda () (await (A:Later 1))))", "2")]
    [InlineData("(C:Number (async-lambda () 2))", "3")]
    [InlineData("(C:Text (async-lambda (n) (await (A:Later \"a\"))))", "\"a!\"")]
    [InlineData("(C:Value (async-lambda () (await (A:Later 4))))", "4")]
    [InlineData("(C:Run (async-lambda () (await (A:Nothing))))", "nil")]
    [InlineData("(C:RunValue (async-lambda () (await (A:Nothing))))", "nil")]
    [InlineData("(C:Number (lambda () (A:Later 5)))", "6")]
    [InlineData("(C:Number (cast System.Func<System.Threading.Tasks.Task<System.Int32>> (async-lambda () 6)))", "7")]
    public async Task AsyncFunctions_AreGivenAsDelegatesThatGiveTasks(string body, string expected) =>
        Assert.Equal(expected, await Eval($"{Calls}(define-async (f) (await {body})) (f)"));

    [Theory]
    [InlineData("(C:Which (async-lambda () 1))", "\"task\"")]
    [InlineData("(C:Best (async-lambda () 1))", "\"task of object\"")]
    public void AnAsyncFunction_PrefersTheDelegateThatGivesATask(string source, string expected)
    {
        using var own = new Evaluator();
        Assert.Equal(expected, Run(own, Calls + source).ToSyntax());
    }

    [Fact]
    public async Task TaskRun_TakesAnAsyncFunction() =>
        Assert.Equal("1", await Eval(
            "(define-async (f) (await (System.Threading.Tasks.Task:Run (async-lambda () (await (A:Later 1)))))) (f)"));

    [Theory]
    [InlineData("(C:Number (async-lambda (x) 1))")]
    [InlineData("(C:Text (async-lambda () \"a\"))")]
    [InlineData("(C:Sync (async-lambda () 1))")]
    public void AnAsyncFunction_MustFitTheDelegate(string source)
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => Run(own, Calls + source));
        Assert.StartsWith("No Lispish.Tests.Callers:", error.Detail);
    }

    [Theory]
    [InlineData("(C:Number (async-lambda () \"x\"))")]
    [InlineData("(C:Number (async-lambda () (await (A:Later \"x\"))))")]
    public async Task AResultOfTheWrongType_FaultsTheTask(string body)
    {
        var error = await Fails($"{Calls}(define-async (f) (await {body})) (f)");
        Assert.Equal("A task of System.Int32 was expected, but its result was \"x\"", error.Detail);
    }

    [Theory]
    [InlineData("(C:Start (async-lambda () (nope)))")]
    [InlineData("(C:Start (async-lambda () (await (A:Nothing)) (nope)))")]
    public async Task AnErrorInADelegate_FaultsItsTask(string source)
    {
        using var own = new Evaluator();
        var task = TaskOfRun(own, Setup + Calls + source);
        var error = await Assert.ThrowsAsync<EvalException>(() => task);
        Assert.Equal("Unbound symbol: nope", error.Detail);
    }

    private static Task TaskOfRun(Evaluator evaluator, string source) =>
        Assert.IsAssignableFrom<Task>(Assert.IsType<DotNetObject>(Run(evaluator, source)).Value);

    [Theory]
    [InlineData("(C:Fire (async-lambda () (nope)))")]
    [InlineData("(C:Fire (async-lambda () (await (A:Nothing)) (nope)))")]
    [InlineData("(define h (new Lispish.Tests.Holder)) (add! (.Raised h) (async-lambda (s e) (await (A:Nothing)) (nope))) (.Raise h)")]
    public async Task AnErrorInAnAsyncEventHandler_IsReported(string source)
    {
        var reported = new TaskCompletionSource<Exception>();
        using var evaluator = new Evaluator { UnhandledAsyncError = reported.SetResult };
        Run(evaluator, Setup + Calls + source);
        var error = Assert.IsType<EvalException>(await reported.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal("Unbound symbol: nope", error.Detail);
    }

    [Fact]
    public async Task AnAsyncEventHandler_Runs()
    {
        using var evaluator = new Evaluator();
        var task = TaskFrom(evaluator, """
            (define source (new System.Threading.Tasks.TaskCompletionSource<System.Int32>))
            (define h (new Lispish.Tests.Holder))
            (define done (new System.Threading.Tasks.TaskCompletionSource<System.Int32>))
            (define (on s e) nil)
            (add! (.Raised h) (async-lambda (s e) (.SetResult done (await (.Task source)))))
            (.Raise h)
            (.SetResult source 3)
            (define-async (f) (await (.Task done)))
            (f)
            """);
        Assert.Equal(3L, await task);
    }
}
