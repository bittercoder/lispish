using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public static class DelegateFixture
{
    public static int Apply(Func<int, int, int> f) => f(2, 3);
    public static string Run(Action<int> action)
    {
        action(1);
        action(2);
        return "done";
    }

    public static int OnAnotherThread(Func<int> f) => Task.Run(f).GetAwaiter().GetResult();
}

public class DotNetDelegateTests
{
    private const string Setup =
        "(define l (new System.Collections.Generic.List<System.Int32> '(3 1 2))) ";

    [Theory]
    [InlineData("(.Sort l (lambda (a b) (- a b))) (map (lambda (x) x) l)", "(1 2 3)")]
    [InlineData("(define (down a b) (- b a)) (.Sort l down) (map (lambda (x) x) l)", "(3 2 1)")]
    [InlineData("(.Find l (lambda (x) (< x 2)))", "1")]
    [InlineData("(.Count (.FindAll l (lambda (x) (> x 1))))", "2")]
    [InlineData("(Lispish.Tests.DelegateFixture:Apply +)", "5")]
    [InlineData("(Lispish.Tests.DelegateFixture:Apply (lambda (& all) (apply * all)))", "6")]
    [InlineData("(define seen ()) (Lispish.Tests.DelegateFixture:Run (lambda (x) (define seen x)))", "\"done\"")]
    [InlineData("(Lispish.Tests.DelegateFixture:OnAnotherThread (lambda () 7))", "7")]
    [InlineData("(map (lambda (x) x) (System.Linq.Enumerable:Where '(1 2 3) (lambda (x) (> x 1))))", "(2 3)")]
    [InlineData("(first (System.Linq.Enumerable:Where l (lambda (x) (< x 3))))", "1")]
    [InlineData("(map (lambda (x) x) (System.Linq.Enumerable:Select l (lambda (x) (* x 10))))", "(30 10 20)")]
    [InlineData("(first (System.Linq.Enumerable:OrderBy l (lambda (x) x)))", "1")]
    [InlineData("(System.Linq.Enumerable:Count l (lambda (x) (> x 1)))", "2")]
    [InlineData("(System.Linq.Enumerable:Aggregate l (lambda (a b) (+ a b)))", "6")]
    public void Calls(string source, string expected) =>
        Assert.Equal(expected, Eval(Setup + source));

    [Theory]
    [InlineData("The function takes 1 argument(s) but was given 2", "(.Sort l (lambda (a) a))")]
    [InlineData("Division by zero", "(.Sort l (lambda (a b) (/ 1 0)))")]
    [InlineData("A delegate returning System.Int32 was given \"no\"", "(Lispish.Tests.DelegateFixture:Apply (lambda (a b) \"no\"))")]
    public void Errors(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(Setup + source));
        Assert.Contains(message.StartsWith("The function") ? "method takes" : message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }
}
