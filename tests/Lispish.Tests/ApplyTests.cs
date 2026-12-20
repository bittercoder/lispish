using Lispish;

namespace Lispish.Tests;

/// <summary><c>(apply function argument... list)</c> calls the function with the list's items as arguments.</summary>
public class ApplyTests
{
    private static string Eval(string source, int maxDepth = 10_000)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(apply + (list 1 2 3))", "6")]
    [InlineData("(apply + 1 2 (list 3 4))", "10")]
    [InlineData("(apply + 1 (list 2))", "3")] // a built-in with a route for two arguments
    [InlineData("(apply list '())", "()")]
    [InlineData("(apply list 1 nil)", "(1)")]
    [InlineData("(apply list (take 2 (list 1 2 3)))", "(1 2)")]
    [InlineData("(define (f a & more) (list a more)) (apply f (list 1 2 3))", "(1 (2 3))")]
    [InlineData("(apply (lambda (a b) (- a b)) '(5 3))", "2")]
    [InlineData("(apply first (list (list 7 8)))", "7")] // a generic function
    [InlineData("(apply apply (list + (list 1 2)))", "3")]
    public void SpreadsTheLastArgument(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(first (map (lambda (xs) (apply + xs)) (list (list 1 2))))", "3")]
    [InlineData("(define (two f) (apply f 1 (list 2))) (first (map two (list list)))", "(1 2)")]
    // apply itself passed to a built-in: its one argument is the function, so there is no list
    [InlineData("(define (call f) (apply f (list 1 2))) (first (map call (list + *)))", "3")]
    [InlineData("(define apply-to-list apply) (apply-to-list + (list 1 2))", "3")]
    public void WorksInsideFunctionsPassedToBuiltIns(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void CanBeCalledByABuiltIn() =>
        Assert.Equal("(1)", Eval("(define (one a) a) (take 1 (map (lambda (f) (apply f (list 1))) (list one)))"));

    [Fact]
    public void IsATailCall() => Assert.Equal(
        "done", Eval("(define (f n) (if (= n 0) 'done (apply f (list (- n 1))))) (f 10000)", maxDepth: 1));

    [Theory]
    [InlineData("(apply +)", "apply expects (apply function argument... list)")]
    [InlineData("(apply)", "apply expects (apply function argument... list)")]
    [InlineData("(apply 1 (list 2))", "apply: expected a function, got 1")]
    [InlineData("(apply + 1)", "apply: expected a list, got 1")]
    [InlineData("(define (g a) a) (apply g (list 1 2))", "The function g takes 1 argument(s) but was given 2")]
    public void ReportsMistakes(string source, string message)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }
}
