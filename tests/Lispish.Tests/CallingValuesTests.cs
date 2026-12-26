using Lispish;

namespace Lispish.Tests;

/// <summary>Keywords and immutable maps, sets and vectors called to look something up.</summary>
public class CallingValuesTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(:a {:a 1})", "1")]
    [InlineData("(:b {:a 1})", "nil")]
    [InlineData("(:b {:a 1} 2)", "2")]
    [InlineData("(:a {:a nil} 2)", "nil")]
    [InlineData("(:a nil)", "nil")]
    [InlineData("(:a nil 2)", "2")]
    [InlineData("(define d (mutable-dict (:a 1))) (:a d)", "1")]
    [InlineData("(define (f m) (:a m)) (f {:a 1})", "1")]
    public void AKeywordLooksItselfUp(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("({:a 1} :a)", "1")]
    [InlineData("({:a 1} :b)", "nil")]
    [InlineData("({:a 1} :b 2)", "2")]
    [InlineData("(define m {\"x\" 1}) (m \"x\")", "1")]
    [InlineData("({nil 1} nil)", "1")]
    public void AMapLooksAKeyUp(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(#{1 2} 2)", "2")]
    [InlineData("(#{1 2} 3)", "nil")]
    [InlineData("((set 1 2) 1)", "1")]
    public void ASetGivesTheItemItHolds(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(#(10 20) 1)", "20")]
    [InlineData("(define v #(10 20)) (v 0)", "10")]
    public void AVectorGivesTheItemAtAnIndex(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(define d (mutable-dict (:a 1))) (d :a)")]
    [InlineData("(define s (mutable-set 1)) (s 1)")]
    public void AMutableCollectionIsNotAFunction(string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal("Not a function", error.Diagnostic.Title);
    }
}
