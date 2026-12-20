namespace Lispish.Tests;

public interface IRefTask
{
    Task M(ref int x);
}

public partial class AsyncTests
{
    // Defines what is given, then awaits (f).
    private static Task<string> Method(string definitions, string body) =>
        Eval($"{definitions} (define-async (f) {body}) (f)");

    [Theory]
    [InlineData("System.Threading.Tasks.Task<int>", "(+ (await (A:Later 1)) x)", "3")]
    [InlineData("System.Threading.Tasks.ValueTask<int>", "(+ (await (A:Later 1)) x)", "3")]
    [InlineData("System.Threading.Tasks.Task<string>", "(do (await (A:Nothing)) (.ToString x))", "\"2\"")]
    [InlineData("System.Threading.Tasks.Task<object>", "(list (await (A:Later x)))", "(2)")]
    [InlineData("System.Threading.Tasks.Task", "(await (A:Nothing))", "nil")]
    [InlineData("System.Threading.Tasks.ValueTask", "(await (A:Nothing))", "nil")]
    [InlineData("System.Threading.Tasks.Task<int>", "(do (dotimes (i 2) (await (A:Nothing))) x)", "2")]
    public async Task AMethodThatReturnsATask_CanAwait(string returns, string body, string expected) =>
        Assert.Equal(expected, await Method(
            $"(defclass T (method M (this (x int)) {returns} {body}))", "(await (.M (new T) 2))"));

    [Fact]
    public async Task AStaticMethodCanAwait() =>
        Assert.Equal("2", await Method(
            "(defclass T (static M ((x int)) System.Threading.Tasks.Task<int> (+ 1 (await (A:Later x)))))", "(await (T:M 1))"));

    [Fact]
    public async Task AMethodCanAwaitAndUseItself() =>
        Assert.Equal("5", await Method("""
            (defclass T
              (property N int)
              (method M (this) System.Threading.Tasks.Task<int> (+ (await (A:Later 1)) (.N this))))
            """, "(await (.M (new T 4)))"));

    [Fact]
    public async Task ADefaultMethodOfAnInterfaceCanAwait() =>
        Assert.Equal("2", await Method("""
            (definterface I (M (this (x int)) System.Threading.Tasks.Task<int> (+ 1 (await (A:Later x)))))
            (defclass T (:implements I))
            """, "(await (.M (cast I (new T)) 1))"));

    [Fact]
    public async Task AMethodThatImplementsAnInterfaceTakesItsReturnTypeFromIt() =>
        Assert.Equal("2", await Method("""
            (definterface I (M (this (x int)) System.Threading.Tasks.Task<int>))
            (defclass T (:implements I (M (this x) (+ 1 (await (A:Later x))))))
            """, "(await (.M (new T) 1))"));

    [Fact]
    public async Task AReifiedMethodCanAwait() =>
        Assert.Equal("11", await Method(
            "(definterface I (M (this (x int)) System.Threading.Tasks.Task<int>))",
            "(let (n 10) (await (.M (reify (:implements I (M (this x) (+ n (await (A:Later x)))))) 1)))"));

    [Theory]
    [InlineData("(await (A:Nothing)) (nope)", "Unbound symbol: nope")]
    [InlineData("(nope) (await (A:Nothing))", "Unbound symbol: nope")]
    [InlineData("(await (A:Nothing)) \"x\"", "A task of System.Int32 was expected, but its result was \"x\"")]
    public async Task AnErrorInAnAsyncMethod_FaultsItsTask(string body, string message)
    {
        using var evaluator = new Evaluator();
        var task = TaskOfRun(evaluator, $"{Setup}(defclass T (method M (this) System.Threading.Tasks.Task<int> {body})) (.M (new T))");
        var error = await Assert.ThrowsAsync<EvalException>(() => task);
        Assert.Equal(message, error.Detail);
    }

    [Theory]
    [InlineData("(defclass T (method M (this) int (await (A:Later 1))))", "M returns System.Int32")]
    [InlineData("(defclass T (method M (this) void (await (A:Nothing))))", "M returns void")]
    [InlineData("(defclass T (static M () object (await (A:Nothing))))", "M returns System.Object")]
    [InlineData("(definterface I (M (this) int (await (A:Later 1))))", "M returns System.Int32")]
    [InlineData("(definterface I (M (this) int)) (reify (:implements I (M (this) (await (A:Later 1)))))",
        "M returns System.Int32")]
    [InlineData("(defclass T (constructor (this) (await (A:Nothing))))", "a constructor returns nothing")]
    public void AwaitInAMethodThatDoesNotReturnATask_IsAnError(string source, string which)
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => Run(own, Setup + source));
        Assert.Equal($"await can only be used in a method that returns a Task or ValueTask, and {which}", error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Fact]
    public void AwaitInAMethodWithARefParameter_IsAnError()
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => Run(own, Setup
            + "(defclass T (:implements Lispish.Tests.IRefTask (M (this x) (await (A:Nothing)))))"));
        Assert.Equal("await cannot be used in a method with out or ref parameters", error.Detail);
    }

    [Fact]
    public async Task BaseArgumentsCanAwait() =>
        Assert.Equal("true", await Method(
            "(defclass T (method Same (this) System.Threading.Tasks.Task<bool> (base .Equals this (await (A:Later this)))))",
            "(await (.Same (new T)))"));
}
