using Lispish;

namespace Lispish.Tests;

public class ListFunctionTests
{
    // Evaluates each expression in turn and returns the last result.
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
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
    [InlineData("(list)", "()")]
    [InlineData("(list 1 2 3)", "(1 2 3)")]
    [InlineData("(list (+ 1 1) \"a\" nil (list))", "(2 \"a\" nil ())")] // arguments are evaluated
    [InlineData("(empty? '())", "true")]
    [InlineData("(empty? (list))", "true")]
    [InlineData("(empty? nil)", "true")]
    [InlineData("(empty? '(1))", "false")]
    [InlineData("(empty? '(nil))", "false")]
    [InlineData("(empty? (rest '(1)))", "true")]
    [InlineData("(define (sum xs) (if (empty? xs) 0 (+ (car xs) (sum (cdr xs))))) (sum (list 1 2 3))", "6")]
    [InlineData("(define (range a b) (if (> a b) '() (cons a (range (+ a 1) b)))) (range 1 5)", "(1 2 3 4 5)")]
    [InlineData("(define (map f xs) (if (empty? xs) '() (cons (f (first xs)) (map f (rest xs))))) (map (lambda (n) (* n n)) '(1 2 3))", "(1 4 9)")]
    public void Evaluates(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(cons 1 2)", "cons: expected a list, got 2", 9)]
    [InlineData("(cons 1 \"ab\")", "cons: expected a list, got \"ab\"", 9)]
    [InlineData("(cons 1)", "cons takes exactly two arguments", 1)]
    [InlineData("(cons 1 '() '())", "cons takes exactly two arguments", 1)]
    [InlineData("(first 1)", "first: expected a list, got 1", 8)]
    [InlineData("(first)", "first takes exactly one argument", 1)]
    [InlineData("(rest :a)", "rest: expected a list, got :a", 7)]
    [InlineData("(rest '() '())", "rest takes exactly one argument", 1)]
    [InlineData("(empty? 0)", "empty?: expected a list, got 0", 9)]
    [InlineData("(empty? \"\")", "empty?: expected a list, got \"\"", 9)]
    [InlineData("(empty?)", "empty? takes exactly one argument", 1)]
    public void Rejects(string source, string message, int column)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.Equal(new SourcePosition(1, column), error.Position); // of the argument, where one is at fault
    }
}
