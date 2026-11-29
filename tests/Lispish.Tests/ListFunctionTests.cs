using Lispish;

namespace Lispish.Tests;

public class ListFunctionTests
{
    // Evaluates each expression in turn and returns the last result.
    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(cons 1 '(2 3))", "(1 2 3)")]
    [InlineData("(cons 1 '())", "(1)")]
    [InlineData("(cons 1 nil)", "(1)")]
    [InlineData("(cons '(1) '(2))", "((1) 2)")]
    [InlineData("(cons nil '())", "(nil)")]
    [InlineData("(cons 1 (cons 2 (cons 3 '())))", "(1 2 3)")]
    [InlineData("(define xs '(2 3)) (cons 1 xs) xs", "(2 3)")] // the original is unchanged
    [InlineData("(first '(1 2 3))", "1")]
    [InlineData("(first '((1 2) 3))", "(1 2)")]
    [InlineData("(first '())", "nil")]
    [InlineData("(first nil)", "nil")]
    [InlineData("(rest '(1 2 3))", "(2 3)")]
    [InlineData("(rest '(1))", "()")]
    [InlineData("(rest '())", "()")]
    [InlineData("(rest nil)", "()")]
    [InlineData("(first (rest '(1 2 3)))", "2")]
    // car and cdr are other names for first and rest
    [InlineData("(car '(1 2 3))", "1")]
    [InlineData("(cdr '(1 2 3))", "(2 3)")]
    [InlineData("(car (cdr '(1 2 3)))", "2")]
    [InlineData("(equals car first)", "true")]
    [InlineData("(equals cdr rest)", "true")]
    // first-class functions
    [InlineData("(define head car) (head '(9 8))", "9")]
    [InlineData("(define (apply-to f x) (f x)) (apply-to rest '(1 2))", "(2)")]
    // consed lists compare like any other list
    [InlineData("(= (cons 1 '(2)) '(1 2))", "true")]
    [InlineData("(= (rest '(1)) '())", "true")]
    [InlineData("(= nil '())", "false")]
    public void Evaluates(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(cons 1 2)", "cons: expected a list, got 2")]
    [InlineData("(cons 1 \"ab\")", "cons: expected a list, got \"ab\"")]
    [InlineData("(cons 1)", "cons takes exactly two arguments")]
    [InlineData("(cons 1 '() '())", "cons takes exactly two arguments")]
    [InlineData("(first 1)", "first: expected a list, got 1")]
    [InlineData("(first)", "first takes exactly one argument")]
    [InlineData("(rest :a)", "rest: expected a list, got :a")]
    [InlineData("(rest '() '())", "rest takes exactly one argument")]
    public void Rejects(string source, string message)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.Equal(new SourcePosition(1, 1), error.Position);
    }
}
