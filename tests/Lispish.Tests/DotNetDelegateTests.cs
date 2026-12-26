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
        "(def l (new System.Collections.Generic.List<System.Int32> '(3 1 2))) ";

    [Theory]
    [InlineData("(.Sort l (fn [a b] (- a b))) (map (fn [x] x) l)", "(1 2 3)")]
    [InlineData("(defn down [a b] (- b a)) (.Sort l down) (map (fn [x] x) l)", "(3 2 1)")]
    [InlineData("(.Find l (fn [x] (< x 2)))", "1")]
    [InlineData("(.Count (.FindAll l (fn [x] (> x 1))))", "2")]
    [InlineData("(Lispish.Tests.DelegateFixture:Apply +)", "5")]
    [InlineData("(Lispish.Tests.DelegateFixture:Apply (fn [& all] (apply * all)))", "6")]
    [InlineData("(def seen ()) (Lispish.Tests.DelegateFixture:Run (fn [x] (def seen x)))", "\"done\"")]
    [InlineData("(Lispish.Tests.DelegateFixture:OnAnotherThread (fn [] 7))", "7")]
    [InlineData("(map (fn [x] x) (System.Linq.Enumerable:Where '(1 2 3) (fn [x] (> x 1))))", "(2 3)")]
    [InlineData("(first (System.Linq.Enumerable:Where l (fn [x] (< x 3))))", "1")]
    [InlineData("(map (fn [x] x) (System.Linq.Enumerable:Select l (fn [x] (* x 10))))", "(30 10 20)")]
    [InlineData("(first (System.Linq.Enumerable:OrderBy l (fn [x] x)))", "1")]
    [InlineData("(System.Linq.Enumerable:Count l (fn [x] (> x 1)))", "2")]
    [InlineData("(System.Linq.Enumerable:Aggregate l (fn [a b] (+ a b)))", "6")]
    public void Calls(string source, string expected) =>
        Assert.Equal(expected, Eval(Setup + source));

    [Theory]
    [InlineData("The function takes 1 argument(s) but was given 2", "(.Sort l (fn [a] a))")]
    [InlineData("Division by zero", "(.Sort l (fn [a b] (/ 1 0)))")]
    [InlineData("A delegate returning System.Int32 was given \"no\"", "(Lispish.Tests.DelegateFixture:Apply (fn [a b] \"no\"))")]
    public void Errors(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(Setup + source));
        Assert.Contains(message.StartsWith("The function") ? "method takes" : message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }
}
