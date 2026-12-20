using System.Reflection;

namespace Lispish.Tests;

/// <summary>A disposed evaluator runs no more code, and nothing in .NET calls into it.</summary>
[Collection(RunsAloneCollection.Name)]
public class EvaluatorDisposeTests
{
    [Fact]
    public async Task ADisposedEvaluatorRunsNoMoreCode()
    {
        using var evaluator = new Evaluator();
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
        using var evaluator = new Evaluator();
        evaluator.Dispose();
        evaluator.Dispose();
    }

    [Fact]
    public void DisposingEndsProcesses()
    {
        using var evaluator = new Evaluator { ProcessThreads = 1 };
        evaluator.EvalAll("(define p (spawn (async-lambda () (receive :never nil))))");
        Assert.True(evaluator.HasLiveProcesses);
        evaluator.Dispose();

        Assert.False(evaluator.HasLiveProcesses);
    }

    private const string Calc = """
        (defclass Calc
          (static Add ((a int) (b int)) int (+ a b))
          (static Touch () void (raise-error "ran")))
        """;

    [Fact]
    public void AClassMethodNoLongerCallsInOnceDisposed()
    {
        using var evaluator = new Evaluator();
        var type = (Type)((DotNetObject)evaluator.EvalAll(Calc + " (typeof Calc)")).Value!;
        var add = type.GetMethod("Add")!;
        var touch = type.GetMethod("Touch")!;
        Assert.Equal(5, add.Invoke(null, [2, 3]));
        evaluator.Dispose();

        var thrown = Assert.Throws<TargetInvocationException>(() => add.Invoke(null, [2, 3]));
        Assert.IsType<ObjectDisposedException>(thrown.InnerException);
        touch.Invoke(null, []); // a method that returns nothing does nothing, as a callback must not throw
    }

    [Fact]
    public void ADelegateNoLongerCallsInOnceDisposed()
    {
        using var evaluator = new Evaluator();
        var function = (Func<int, int>)Holder.Keep(evaluator, "(lambda (x) x)");
        var action = (Action<int>)Holder.KeepAction(evaluator, "(lambda (x) (raise-error \"ran\"))");
        Assert.Equal(3, function(3));
        evaluator.Dispose();

        Assert.Throws<ObjectDisposedException>(() => function(3));
        action(3); // nothing catches what a callback throws, so one that returns nothing does nothing
    }

    /// <summary>Takes a delegate from Lispish, as .NET code given a function does.</summary>
    public static class Holder
    {
        [ThreadStatic] private static Delegate? _given;

        public static void Take(Func<int, int> function) => _given = function;
        public static void TakeAction(Action<int> action) => _given = action;

        internal static Delegate Keep(Evaluator evaluator, string function, string take = "Take")
        {
            evaluator.EvalAll($"(Lispish.Tests.EvaluatorDisposeTests+Holder:{take} {function})");
            return _given!;
        }

        internal static Delegate KeepAction(Evaluator evaluator, string function) =>
            Keep(evaluator, function, "TakeAction");
    }

    public class Bell
    {
        public static event Action? Tolled;
        public event Action? Rang;

        public static int Tolling => Tolled?.GetInvocationList().Length ?? 0;
        public int Ringing => Rang?.GetInvocationList().Length ?? 0;
    }

    [Fact]
    public void DisposingRemovesTheHandlersThatWereAdded()
    {
        var bell = new Bell();
        var others = 0;
        Action other = () => others++;
        bell.Rang += other;
        using var evaluator = new Evaluator();
        evaluator.Define("bell", _ => Evaluator.FromDotNet(bell));
        evaluator.EvalAll("""
            (define b (bell))
            (define f (lambda () nil))
            (add! (.Rang b) f)
            (add! Lispish.Tests.EvaluatorDisposeTests+Bell:Tolled f)
            """);
        Assert.Equal((2, 1), (bell.Ringing, Bell.Tolling));

        evaluator.Dispose();

        Assert.Equal((1, 0), (bell.Ringing, Bell.Tolling));
    }
}
