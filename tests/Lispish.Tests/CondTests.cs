using Lispish;

namespace Lispish.Tests;

/// <summary><c>(cond test result...)</c> takes the result paired with the first test that is true, as in Clojure.</summary>
public class CondTests
{
    private static string Eval(string source, int maxDepth = 10_000)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(cond true 1 true 2)", "1")]
    [InlineData("(cond false 1 false 2 true 3)", "3")]
    [InlineData("(cond (= 1 2) 'no :else 'yes)", "yes")]
    [InlineData("(cond false 1)", "nil")]
    [InlineData("(cond)", "nil")]
    // neither the results not taken nor the tests after the one taken are evaluated
    [InlineData("(cond false (missing) true 'ok (missing) (missing))", "ok")]
    public void TakesTheFirstTrueClause(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void AResultIsInTailPosition() => Assert.Equal(
        "done", Eval("(defn f [n] (cond (= n 0) 'done :else (f (- n 1)))) (f 10000)", maxDepth: 1));

    [Theory]
    [InlineData("(cond true)")]
    [InlineData("(cond true 1 false)")] // reported even though an earlier clause would be taken
    public void NeedsAResultForEveryTest(string source) => Assert.Equal(
        "cond expects pairs of a test and a result", Assert.Throws<EvalException>(() => Eval(source)).Detail);
}
