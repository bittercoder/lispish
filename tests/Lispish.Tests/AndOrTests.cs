using Lispish;

namespace Lispish.Tests;

/// <summary><c>and</c> and <c>or</c> stop as soon as the answer is known, take and give Booleans.</summary>
public class AndOrTests
{
    private static string Eval(string source, int maxDepth = 10_000)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(and)", "true")]
    [InlineData("(and true)", "true")]
    [InlineData("(and true true true)", "true")]
    [InlineData("(and true false true)", "false")]
    [InlineData("(and false (missing))", "false")]
    [InlineData("(or)", "false")]
    [InlineData("(or true)", "true")]
    [InlineData("(or false false true)", "true")]
    [InlineData("(or false false)", "false")]
    [InlineData("(or true (missing))", "true")]
    public void TakesAndGivesBooleans(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(defn f [n] (and true (if (= n 0) 'done (f (- n 1))))) (f 10000)")]
    [InlineData("(defn f [n] (or (= n 0) (f (- n 1)))) (f 10000)")]
    public void TheLastExpressionIsInTailPosition(string source) => Eval(source, maxDepth: 1);
}
