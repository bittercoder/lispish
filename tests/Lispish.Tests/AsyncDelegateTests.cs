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
    [InlineData("(C:Number (fn-async [] (await (A:Later 1))))", "2")]
    [InlineData("(C:Number (fn-async [] 2))", "3")]
    [InlineData("(C:Text (fn-async [n] (await (A:Later \"a\"))))", "\"a!\"")]
    [InlineData("(C:Value (fn-async [] (await (A:Later 4))))", "4")]
    [InlineData("(C:Run (fn-async [] (await (A:Nothing))))", "nil")]
    [InlineData("(C:RunValue (fn-async [] (await (A:Nothing))))", "nil")]
    [InlineData("(C:Number (fn [] (A:Later 5)))", "6")]
    [InlineData("(C:Number (cast System.Func<System.Threading.Tasks.Task<System.Int32>> (fn-async [] 6)))", "7")]
    public async Task AsyncFunctions_AreGivenAsDelegatesThatGiveTasks(string body, string expected) =>
        Assert.Equal(expected, await Eval($"{Calls}(defn-async f [] (await {body})) (f)"));

    [Theory]
    [InlineData("(C:Which (fn-async [] 1))", "\"task\"")]
    [InlineData("(C:Best (fn-async [] 1))", "\"task of object\"")]
    public void AnAsyncFunction_PrefersTheDelegateThatGivesATask(string source, string expected)
    {
        using var own = new Evaluator();
        Assert.Equal(expected, Run(own, Calls + source).ToSyntax());
    }

    [Fact]
    public async Task TaskRun_TakesAnAsyncFunction() =>
        Assert.Equal("1", await Eval(
            "(defn-async f [] (await (System.Threading.Tasks.Task:Run (fn-async [] (await (A:Later 1)))))) (f)"));

    [Theory]
    [InlineData("(C:Number (fn-async [x] 1))")]
    [InlineData("(C:Text (fn-async [] \"a\"))")]
    [InlineData("(C:Sync (fn-async [] 1))")]
    public void AnAsyncFunction_MustFitTheDelegate(string source)
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => Run(own, Calls + source));
        Assert.StartsWith("No Lispish.Tests.Callers:", error.Detail);
    }

    [Theory]
    [InlineData("(C:Number (fn-async [] \"x\"))")]
    [InlineData("(C:Number (fn-async [] (await (A:Later \"x\"))))")]
    public async Task AResultOfTheWrongType_FaultsTheTask(string body)
    {
        var error = await Fails($"{Calls}(defn-async f [] (await {body})) (f)");
        Assert.Equal("A task of System.Int32 was expected, but its result was \"x\"", error.Detail);
    }

    [Theory]
    [InlineData("(C:Start (fn-async [] (nope)))")]
    [InlineData("(C:Start (fn-async [] (await (A:Nothing)) (nope)))")]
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
    [InlineData("(C:Fire (fn-async [] (nope)))")]
    [InlineData("(C:Fire (fn-async [] (await (A:Nothing)) (nope)))")]
    [InlineData("(def h (new Lispish.Tests.Holder)) (add! (.Raised h) (fn-async [s e] (await (A:Nothing)) (nope))) (.Raise h)")]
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
            (def source (new System.Threading.Tasks.TaskCompletionSource<System.Int32>))
            (def h (new Lispish.Tests.Holder))
            (def done (new System.Threading.Tasks.TaskCompletionSource<System.Int32>))
            (defn on [s e] nil)
            (add! (.Raised h) (fn-async [s e] (.SetResult done (await (.Task source)))))
            (.Raise h)
            (.SetResult source 3)
            (defn-async f [] (await (.Task done)))
            (f)
            """);
        Assert.Equal(3L, await task);
    }
}
