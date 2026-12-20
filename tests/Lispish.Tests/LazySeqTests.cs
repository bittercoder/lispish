using Lispish;

namespace Lispish.Tests;

public class LazySeqTests
{
    private const string From = "(define (numbers-from n) (lazy-seq (cons n (numbers-from (+ n 1)))))";

    private static string Eval(string source, int maxDepth = 100)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(first (numbers-from 5))", "5")]
    [InlineData("(first (rest (rest (numbers-from 5))))", "7")]
    [InlineData("(empty? (numbers-from 0))", "false")]
    [InlineData("(first (cons -1 (numbers-from 0)))", "-1")]
    [InlineData("(first (rest (cons -1 (numbers-from 0))))", "0")]
    public void AnEndlessSequence_CanBeReadFromTheFront(string expression, string expected) =>
        Assert.Equal(expected, Eval(From + expression));

    [Theory]
    [InlineData("(lazy-seq '(1 2 3))", "(1 2 3)")]
    [InlineData("(lazy-seq '())", "()")]
    [InlineData("(lazy-seq nil)", "()")]
    [InlineData("(lazy-seq (cons 1 (lazy-seq (cons 2 nil))))", "(1 2)")]
    [InlineData("(cons 0 (lazy-seq '(1)))", "(0 1)")]
    [InlineData("(rest (lazy-seq '(1 2)))", "(2)")]
    [InlineData("(first (lazy-seq nil))", "nil")]
    [InlineData("(rest (lazy-seq nil))", "()")]
    [InlineData("(empty? (lazy-seq nil))", "true")]
    [InlineData("(lazy-seq 'ignored (list 1))", "(1)")] // the last body expression is the sequence
    [InlineData("(define (up-to n m) (lazy-seq (if (> n m) nil (cons n (up-to (+ n 1) m))))) (up-to 1 5)", "(1 2 3 4 5)")]
    public void FiniteSequences(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void TheBodyDoesNotRunUntilAnItemIsNeeded() =>
        Assert.Equal("ok", Eval("(define s (lazy-seq (no-such-function))) 'ok"));

    [Fact]
    public void TheBodyRunsOnlyOnce()
    {
        using var evaluator = new Evaluator();
        // A symbol bound after the sequence is made shows when the body looks it up: only on first use.
        foreach (var source in new[] { "(define s (lazy-seq (list x)))", "(define x 1)" })
            evaluator.Eval(Parser.Parse(source));
        var first = evaluator.Eval(Parser.Parse("(first s)")).ToSyntax();
        evaluator.Eval(Parser.Parse("(define x 2)"));
        var again = evaluator.Eval(Parser.Parse("(first s)")).ToSyntax();

        Assert.Equal(("1", "1"), (first, again));
    }

    [Fact]
    public void WalkingALongSequence_DoesNotNest() =>
        Assert.Equal("100000", Eval(From + """
            (define (nth s n) (if (= n 0) (first s) (nth (rest s) (- n 1))))
            (nth (numbers-from 0) 100000)
            """, maxDepth: 5));

    [Fact]
    public void SkippingManyItems_DoesNotNest() =>
        Assert.Equal("100000", Eval(From + """
            (define (from-first s limit)
              (lazy-seq (if (< (first s) limit) (from-first (rest s) limit) s)))
            (first (from-first (numbers-from 0) 100000))
            """, maxDepth: 5));

    [Theory]
    [InlineData("(define s (lazy-seq s)) (first s)")]
    [InlineData("(define s (lazy-seq (rest s))) (first s)")]
    public void ASequenceThatDependsOnItself_IsAnError(string source) => Fails("lazy-seq depends on itself", source);

    [Fact]
    public void UnboundedNestingOfSequences_IsReportedNotCrashed() =>
        Fails("Call depth exceeded 100", "(define (deeper) (lazy-seq (rest (deeper)))) (first (deeper))");

    [Fact]
    public void AFailedBody_CanBeRetried()
    {
        using var evaluator = new Evaluator();
        evaluator.Eval(Parser.Parse("(define s (lazy-seq (list y)))"));
        Assert.Throws<EvalException>(() => evaluator.Eval(Parser.Parse("(first s)")));
        evaluator.Eval(Parser.Parse("(define y 3)"));
        Assert.Equal("3", evaluator.Eval(Parser.Parse("(first s)")).ToSyntax());
    }

    [Theory]
    [InlineData("(first (lazy-seq 1))", "lazy-seq: expected a list or sequence, got 1")]
    [InlineData("(lazy-seq)", "lazy-seq expects (lazy-seq body...)")]
    public void Rejects(string source, string message) => Fails(message, source);
}
