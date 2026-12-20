using Lispish;

namespace Lispish.Tests;

/// <summary><c>&amp; name</c> at the end of a parameter list collects the remaining arguments into a list.</summary>
public class VariadicTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(define (f & more) more) (f 1 2 3)", "(1 2 3)")]
    [InlineData("(define (f & more) more) (f)", "()")]
    [InlineData("(define (f a & more) (list a more)) (f 1 2 3)", "(1 (2 3))")]
    [InlineData("(define (f a & more) (list a more)) (f 1)", "(1 ())")]
    [InlineData("((lambda (a b & c) (list a b c)) 1 2 3 4)", "(1 2 (3 4))")]
    [InlineData("((lambda (& c) c) (+ 1 1) 'x)", "(2 x)")]
    [InlineData("(define f (lambda (& c) c)) f", "#<function f>")]
    // more than a scope holds before it moves to a dictionary
    [InlineData("(define (f a b c d e f g h i & j) (list a i j)) (f 1 2 3 4 5 6 7 8 9 10)", "(1 9 (10))")]
    // a tail call to a variadic function
    [InlineData("(define (f n & acc) (if (= n 0) acc (f (- n 1) n))) (f 100000)", "(1)")]
    public void CollectsTheRemainingArguments(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(define (f a b & c) c) (f 1)", "The function f takes at least 2 argument(s) but was given 1")]
    [InlineData("((lambda (a & c) c))", "The function takes at least 1 argument(s) but was given 0")]
    [InlineData("(lambda (a &) a)", "& must be followed by exactly one parameter name")]
    [InlineData("(lambda (& a b) a)", "& must be followed by exactly one parameter name")]
    [InlineData("(lambda (& &) 1)", "& must be followed by exactly one parameter name")]
    [InlineData("(lambda (a & a) a)", "Duplicate parameter: a")]
    [InlineData("(lambda (& 1) 1)", "Parameters must be symbols, got 1")]
    [InlineData("(defgeneric g (a & b))", "defgeneric: variadic parameters are not supported")]
    [InlineData("(defgeneric g (a b)) (defmethod g (a & b) 1)", "defmethod: variadic parameters are not supported")]
    [InlineData("(defprotocol p (g (a & b)))", "defprotocol: variadic parameters are not supported")]
    [InlineData("(defgeneric g (a b)) (defprotocol p (h (a))) (extend list p (h (&) 1))",
        "extend: variadic parameters are not supported")]
    public void ReportsMistakes(string source, string message) =>
        Assert.Equal(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);
}
