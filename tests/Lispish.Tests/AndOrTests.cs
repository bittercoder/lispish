using Lispish;

namespace Lispish.Tests;

/// <summary><c>and</c> and <c>or</c> stop as soon as the answer is known, and give the value that decided it.</summary>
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
    [InlineData("(and 1)", "1")]
    [InlineData("(and 1 2 3)", "3")]
    [InlineData("(and 1 nil 3)", "nil")]
    [InlineData("(and false (missing))", "false")]
    [InlineData("(or)", "nil")]
    [InlineData("(or 1)", "1")]
    [InlineData("(or nil false 3)", "3")]
    [InlineData("(or false nil)", "nil")]
    [InlineData("(or nil false)", "false")]
    [InlineData("(or 1 (missing))", "1")]
    [InlineData("(and 0 \"\" '())", "()")] // only nil and false are false
    public void GivesTheDecidingValue(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(define (f n) (and true (if (= n 0) 'done (f (- n 1))))) (f 10000)")]
    [InlineData("(define (f n) (or (= n 0) (f (- n 1)))) (f 10000)")]
    public void TheLastExpressionIsInTailPosition(string source) => Eval(source, maxDepth: 1);
}
