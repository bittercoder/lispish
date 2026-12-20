using Lispish;

namespace Lispish.Tests;

public class SequenceEqualityTests
{
    private const string Definitions = """
        (define (numbers-from n) (lazy-seq (cons n (numbers-from (+ n 1)))))
        (define (deeper) (lazy-seq (list (deeper))))
        """;

    private static SExprBase Eval(string expression)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var e in Parser.ParseAll(Definitions + expression)) result = evaluator.Eval(e);
        return result;
    }

    [Theory]
    [InlineData("(= (lazy-seq '(1 2)) '(1 2))", "true")]
    [InlineData("(= '(1 2) (lazy-seq '(1 2)))", "true")]
    [InlineData("(= (lazy-seq '(1 2)) (lazy-seq '(1 2)))", "true")]
    [InlineData("(= (cons 1 (lazy-seq '(2))) '(1 2))", "true")]
    [InlineData("(= (lazy-seq nil) '())", "true")]
    [InlineData("(= (lazy-seq nil) nil)", "false")] // as with the empty list
    [InlineData("(= (lazy-seq '(1 2)) '(1 3))", "false")]
    [InlineData("(= (lazy-seq '(1)) '(1.0))", "false")] // items must be of the same type
    [InlineData("(= (numbers-from 0) '(0 1 2))", "false")] // stops at the first difference
    [InlineData("(= (list (lazy-seq '(1))) '((1)))", "true")]
    [InlineData("(= '((1)) (list (lazy-seq '(1))))", "true")]
    [InlineData("(/= (lazy-seq '(1)) '(1))", "false")]
    [InlineData("(equals (lazy-seq '(1 2)) '(1 2))", "true")]
    [InlineData("(equals (lazy-seq '(1)) '(1b))", "false")]
    [InlineData("(equals (list (cons 1 (lazy-seq nil))) '((1)))", "true")]
    [InlineData("(define s (numbers-from 0)) (= s s)", "true")] // the same sequence needs no walking
    public void SequencesCompareByTheirContents(string source, string expected) =>
        Assert.Equal(expected, Eval(source).ToSyntax());

    [Fact]
    public void EqualValues_HaveEqualHashCodes()
    {
        var lazy = Eval("(list (lazy-seq '(1)))");
        var plain = Eval("'((1))");

        Assert.True(lazy.Equals(plain));
        Assert.Equal(lazy.GetHashCode(), plain.GetHashCode());
    }

    [Theory]
    [InlineData("(= (lazy-seq '(1)) 1)", "=: cannot compare (1) with 1")]
    [InlineData("(< (lazy-seq '(1)) '(2))", "<: cannot compare (1) with (2)")]
    [InlineData("(= (deeper) (deeper))", "Sequences are nested too deeply to compare")]
    public void Rejects(string source, string message)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
    }
}
