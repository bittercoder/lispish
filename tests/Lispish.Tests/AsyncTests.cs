using Lispish;

namespace Lispish.Tests;

/// <summary>Things for Lispish code to await.</summary>
public static class Awaitables
{
    public static ValueTask Done() => ValueTask.CompletedTask;
    public static ValueTask<int> Value(int value) => new(value);
    public static async ValueTask<int> LaterValue(int value)
    {
        await Task.Yield();
        return value;
    }
    public static async ValueTask LaterDone() => await Task.Yield();
    public static async Task<object?> Later(object? value)
    {
        await Task.Yield();
        return value;
    }
    public static async Task Nothing() => await Task.Yield();
    public static Task Fails() => Task.FromException(new InvalidOperationException("broken"));
    public static Task Cancelled() => Task.FromCanceled(new CancellationToken(true));
    public static Task<object?> Ready(object? value) => Task.FromResult(value);
}

public partial class AsyncTests
{
    private const string Setup = "(import Lispish.Tests.Awaitables :as A)\n";

    private static SExprBase Run(Evaluator evaluator, string source)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result;
    }

    private static Task<object> TaskFrom(Evaluator evaluator, string source) =>
        Assert.IsAssignableFrom<Task<object>>(Assert.IsType<DotNetObject>(Run(evaluator, source)).Value);

    // What the task that the last expression gives comes to, written as Lispish would.
    private static async Task<string> Eval(string source, int maxDepth = 10_000)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        var result = await TaskFrom(evaluator, Setup + source);
        return ToLispish(result).ToSyntax();
    }

    private static SExprBase ToLispish(object? value) => value switch
    {
        null => NilValue.Instance,
        SExprBase lisp => lisp,
        long n => new IntValue(n),
        int n => new IntValue(n),
        string s => new StringValue(s),
        bool b => b ? BooleanValue.True : BooleanValue.False,
        _ => new DotNetObject(value)
    };

    private static async Task<EvalException> Fails(string source) =>
        await Assert.ThrowsAsync<EvalException>(() => Eval(source));

    [Theory]
    [InlineData("(await (A:Later 1))", "1")]
    [InlineData("(await (A:Value 2))", "2")]
    [InlineData("(await (A:LaterValue 3))", "3")]
    [InlineData("(await (A:Done))", "nil")]
    [InlineData("(await (A:LaterDone))", "nil")]
    [InlineData("(await (A:Nothing))", "nil")]
    [InlineData("(await (System.Threading.Tasks.Task:Delay 1))", "nil")]
    public async Task Await_TakesTasksAndValueTasks(string body, string expected) =>
        Assert.Equal(expected, await Eval($"(define-async (f) {body}) (f)"));

    [Theory]
    [InlineData("(+ (await (A:Later 1)) (await (A:Value 2)))", "3")]
    [InlineData("(list 1 (await (A:Later 2)) 3)", "(1 2 3)")]
    [InlineData("((await (A:Later +)) 1 2)", "3")]
    [InlineData("(.ToString (await (A:Later 5)))", "\"5\"")]
    [InlineData("(if (await (A:Later false)) 1 (await (A:Later 2)))", "2")]
    [InlineData("(cond (= (await (A:Later 1)) 2) :a (await (A:Later true)) (await (A:Later :b)))", ":b")]
    [InlineData("(and (await (A:Later 1)) (await (A:Later 2)))", "2")]
    [InlineData("(and false (await (A:Fails)))", "false")]
    [InlineData("(or (await (A:Later nil)) (await (A:Later 2)) (await (A:Fails)))", "2")]
    [InlineData("(do (await (A:Nothing)) (await (A:Later 4)))", "4")]
    [InlineData("(let (x (await (A:Later 1)) y (+ x (await (A:Later 2)))) (await (A:Nothing)) (* x y))", "3")]
    [InlineData("(define x (await (A:Later 6))) x", "6")]
    [InlineData("(when true (await (A:Later 7)))", "7")]
    [InlineData("(-> (A:Later 8) await (+ 1))", "9")]
    [InlineData("(apply + 1 (list (await (A:Later 2))))", "3")]
    public async Task Await_WorksInsideOtherForms(string body, string expected) =>
        Assert.Equal(expected, await Eval($"(define-async (f) {body}) (f)"));

    [Fact]
    public async Task ValuesKeepTheirTypeFromOneAsyncFunctionToAnother() =>
        Assert.Equal("(1/2 :k (1) #\\a)", await Eval(
            "(define-async (g x) x) (define-async (f) (list (await (g 1/2)) (await (g :k)) (await (g '(1))) (await (g #\\a)))) (f)"));

    [Fact]
    public async Task AsyncLambda_IsAFunction() =>
        Assert.Equal("(2 3)", await Eval("""
            (define-async (f)
              (let (inc (async-lambda (x) (+ 1 (await (A:Later x))))
                    tasks (map inc (list 1 2)))
                (list (await (first tasks)) (await (first (rest tasks))))))
            (f)
            """));

    [Fact]
    public void AsyncFunctions_ArePrintedAndNamedAsFunctions()
    {
        using var evaluator = new Evaluator();
        Assert.Equal("#<function f>", Run(evaluator, "(define-async (f) 1) f").ToSyntax());
        Assert.Equal("#<function g>", Run(evaluator, "(let (g (async-lambda () 1)) g)").ToSyntax());
        Assert.Equal("#<function>", Run(evaluator, "(async-lambda () 1)").ToSyntax());
    }

    [Fact]
    public async Task ACallDoesNotWaitForTheTasksItAwaits()
    {
        using var evaluator = new Evaluator();
        var task = TaskFrom(evaluator, """
            (define source (new System.Threading.Tasks.TaskCompletionSource<System.Int32>))
            (define-async (f) (+ 1 (await (.Task source))))
            (f)
            """);
        Assert.False(task.IsCompleted);
        Run(evaluator, "(.SetResult source 1)");
        Assert.Equal(2L, await task);
    }

    [Theory]
    [InlineData("(define-async (f n) (if (= n 0) :done (await (f (- n 1))))) (f 100000)")]
    [InlineData("(define-async (f n) (await (A:Nothing)) (if (= n 0) :done (await (f (- n 1))))) (f 20000)")]
    [InlineData("""
        (define-async (f n) (cond (= n 0) :done :else (do (let (m (- n 1)) (and true (or false (await (f m))))))))
        (f 100000)
        """)]
    [InlineData("""
        (define-async (ev n) (if (= n 0) :done (await (od (- n 1)))))
        (define-async (od n) (await (A:Done)) (if (= n 0) :odd (await (ev (- n 1)))))
        (ev 20000)
        """)]
    public async Task AsyncTailCalls_DoNotNest(string source) => Assert.Equal(":done", await Eval(source, maxDepth: 2));

    [Fact]
    public async Task OtherAsyncCalls_CountTowardsTheDepthLimit()
    {
        var error = await Fails("(define-async (f n) (+ 1 (await (f n)))) (f 1)");
        Assert.StartsWith("The stack is full after ", error.Detail); // well before the depth limit
    }

    [Fact]
    public async Task AFailedTask_FailsAtTheAwait()
    {
        var error = await Fails("(define-async (f)\n  (await (A:Fails)))\n(f)");
        Assert.Equal("await: broken", error.Detail);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Equal(new SourcePosition(3, 3), error.Position);
    }

    [Fact]
    public async Task AnErrorInAnAsyncFunction_IsInItsTask()
    {
        using var evaluator = new Evaluator();
        var task = TaskFrom(evaluator, "(define-async (f) (await (System.Threading.Tasks.Task:Delay 1)) (nope)) (f)");
        var error = await Assert.ThrowsAsync<EvalException>(() => task);
        Assert.Equal("Unbound symbol: nope", error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(define-async (f) (await 1)) (f)", "await expects a Task or ValueTask, got 1")]
    [InlineData("(define-async (f) (await)) (f)", "await expects (await task)")]
    [InlineData("(define-async (f) `(1 ,(await (A:Done)))) (f)", "await is not supported inside quasiquote yet")]
    public async Task Await_WhereItIsNotSupported_SaysSo(string source, string message)
    {
        var error = await Fails(source);
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    private const string Outside =
        "await can only be used in the body of define-async or async-lambda, not in a function or lazy-seq written inside it";

    [Theory]
    [InlineData("(define (f) (await (A:Done))) (f)")]
    [InlineData("((lambda () (await (A:Done))))")]
    [InlineData("(define-async (f) ((lambda () (await (A:Done))))) (f)")]
    [InlineData("(define-async (f) (first (lazy-seq (list (await (A:Done)))))) (f)")]
    public async Task Await_OutsideAnAsyncFunction_IsAnError(string source)
    {
        var error = await Assert.ThrowsAsync<EvalException>(async () =>
        {
            using var own = new Evaluator();
            if (Run(own, Setup + source) is DotNetObject { Value: Task task }) await task;
        });
        Assert.StartsWith(Outside, error.Detail);
    }

    [Fact]
    public async Task AMacroDefinedAgain_IsLookedAtAgain()
    {
        using var evaluator = new Evaluator();
        Run(evaluator, Setup + "(defmacro m () 1) (define-async (f) (m))");
        Assert.Equal(1L, await TaskFrom(evaluator, "(f)"));
        Run(evaluator, "(defmacro m () '(await (A:Later 2)))");
        Assert.Equal(2L, await TaskFrom(evaluator, "(define-async (g) (m)) (g)"));
    }

    [Fact]
    public async Task AsyncTailCallsThroughAMacro_DoNotRunOutOfExpansions() =>
        Assert.Equal(":done", await Eval(
            "(define-async (f n) (if (= n 0) :done (when true (await (f (- n 1)))))) (f 20000)"));

    [Fact]
    public void MacroexpandAll_LeavesTheParametersOfAnAsyncLambda()
    {
        using var own = new Evaluator();
        Assert.Equal("(async-lambda (when) (when 1))",
            Run(own, "(macroexpand-all '(async-lambda (when) (when 1)))").ToSyntax());
    }
}
