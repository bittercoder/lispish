using Lispish;

namespace Lispish.Tests;

/// <summary><c>(do expr...)</c> evaluates each expression and gives the value of the last.</summary>
public class DoTests
{
    private static string Eval(string source, int maxDepth = 10_000)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(do)", "nil")]
    [InlineData("(do 1)", "1")]
    [InlineData("(do (define x 1) (+ x 1))", "2")]
    [InlineData("(do (define x 1)) x", "1")] // it makes no scope of its own
    [InlineData("(cond true (do (define y 2) y))", "2")]
    public void EvaluatesInOrder(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void TheLastExpressionIsInTailPosition() => Assert.Equal(
        "done", Eval("(define (f n) (do 'x (if (= n 0) 'done (f (- n 1))))) (f 10000)", maxDepth: 1));

    [Fact]
    public void IsCompleted()
    {
        using var own = new Evaluator();
        Assert.Contains("do", new Completer(own).Complete("(d", 2).Items);
    }
}
