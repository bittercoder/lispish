namespace Lispish.Tests;

// Sum, Average, Min and Max have an overload for each type a selector could return, which a Lispish function does not say.
[TestClass(DisableParallelization = true)]
public class LinqAggregateTests
{
    private const string Words = "(def words (list \"fig\" \"apple\" \"kiwi\"))\n";

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Words + source).ToSyntax();
    }

    [Theory]
    [InlineData("(.Sum words (fn [w] (count w)))", "12")]
    [InlineData("(.Average words (fn [w] (count w)))", "4.0")]
    [InlineData("(.Max words (fn [w] (count w)))", "5")]
    [InlineData("(.Min words (fn [w] (count w)))", "3")]
    [InlineData("(.Sum words count)", "12")]
    [InlineData("(.Sum (list {:a 1} {:a 2}) :a)", "3")]
    [InlineData("(System.Linq.Enumerable:Sum (list 1 2) (fn [x] x))", "3")]
    [InlineData("(.Sum (list 1 2) (fn [x] (* x 0.10M)))", "0.30M")]
    [InlineData("(.Sum (list 1 2) (fn [x] (* x 1.5)))", "4.5")]
    [InlineData("(.Sum (list 1 2) (fn [x] (if (= x 1) 1 2.5M)))", "3.5M")]
    [InlineData("(.Sum (list 1 2 3) (fn [x] (if (= x 2) nil x)))", "4")]
    [InlineData("(.Average (list 1 2) (fn [x] nil))", "nil")]
    [InlineData("(.Sum (list) (fn [x] x))", "0")]
    [InlineData("(.Max words (fn [w] w))", "\"kiwi\"")]
    public void TheResultsOfTheFunction_ChooseTheOverload(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void TheFunction_RunsOnceForEachItem() => Assert.Equal("3", Eval(
        "(def calls (atom 0))\n(.Sum words (fn [w] (swap! calls inc) 1))\n@calls"));

    [Fact]
    public void AnExceptionFromTheFunction_IsCaughtAsUsual() => Assert.Equal(":caught", Eval(
        "(try (.Sum words (fn [w] (throw (new System.InvalidOperationException \"no\"))))\n"
        + "  (catch System.InvalidOperationException e :caught))"));

    [Theory]
    [InlineData("(.Sum words (fn [w] w))", ".Sum: the function must return numbers, but it returned \"fig\"")]
    [InlineData("(.Max words (fn [w] (list w)))", ".Max: the function must return numbers, or values of one type that can be compared, but it returned (\"fig\")")]
    [InlineData("(.Sum (list 1 2) (fn [x] (if (= x 1) 1.5 2M)))", ".Sum: the function returned both doubles and decimals, such as 1.5 and 2M")]
    public void ResultsThatDoNotGoTogether_SayWhatWasReturned(string source, string message) =>
        Assert.StartsWith(message, Assert.Throws<EvalException>(() => Eval(source)).Message);
}
