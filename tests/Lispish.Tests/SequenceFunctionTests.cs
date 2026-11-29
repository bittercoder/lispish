using Lispish;

namespace Lispish.Tests;

public class SequenceFunctionTests
{
    private const string From = "(define (numbers-from n) (lazy-seq (cons n (numbers-from (+ n 1)))))";

    private static string Eval(string source, int maxDepth = 100)
    {
        var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(From + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(take 5 (numbers-from 0))", "(0 1 2 3 4)")]
    [InlineData("(take 2 '(1 2 3))", "(1 2)")]
    [InlineData("(take 5 '(1 2))", "(1 2)")]
    [InlineData("(take 0 '(1 2))", "()")]
    [InlineData("(take -1 '(1 2))", "()")]
    [InlineData("(take 2b '(1 2 3))", "(1 2)")]
    [InlineData("(take 99999999999999999999 '(1 2))", "(1 2)")]
    [InlineData("(take 2 nil)", "()")]
    [InlineData("(drop 2 '(1 2 3))", "(3)")]
    [InlineData("(drop 5 '(1 2))", "()")]
    [InlineData("(drop 0 '(1 2))", "(1 2)")]
    [InlineData("(drop -1 '(1 2))", "(1 2)")]
    [InlineData("(drop 2 nil)", "()")]
    [InlineData("(take 3 (drop 100 (numbers-from 0)))", "(100 101 102)")]
    public void TakeAndDrop(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    // nothing is read until an item is needed
    [InlineData("(define s (take 3 (lazy-seq (no-such-function)))) 'ok", "ok")]
    [InlineData("(define s (drop 3 (lazy-seq (no-such-function)))) 'ok", "ok")]
    [InlineData("(first (take 0 (lazy-seq (no-such-function))))", "nil")]
    // taking one item doesn't look for a second
    [InlineData("(take 1 (cons 1 (lazy-seq (no-such-function))))", "(1)")]
    public void TakeAndDrop_AreLazy(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void LongWalks_DoNotNest()
    {
        Assert.Equal("(100000)", Eval("(take 1 (drop 100000 (numbers-from 0)))", maxDepth: 10));
        Assert.Equal("5000", Eval("""
            (define (last-of s) (if (empty? (rest s)) (first s) (last-of (rest s))))
            (last-of (take 5001 (numbers-from 0)))
            """, maxDepth: 10));
    }

    [Theory]
    [InlineData("(take 1)", "take takes exactly two arguments")]
    [InlineData("(drop 1 '() '())", "drop takes exactly two arguments")]
    [InlineData("(take 1.5 '())", "take: expected a whole number, got 1.5")]
    [InlineData("(drop '() 1)", "drop: expected a whole number, got ()")]
    [InlineData("(take 1 2)", "take: expected a list, got 2")]
    public void Rejects(string source, string message) => Fails(message, source);
}
