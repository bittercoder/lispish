using Lispish;

namespace Lispish.Tests;

/// <summary><c>(=> x body)</c>, the short way to write a lambda.</summary>
public class ArrowLambdaTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("((=> x (* x 10)) 2)", "20")]
    [InlineData("((=> (a b) (+ a b)) 1 2)", "3")]
    [InlineData("((=> () 5))", "5")]
    [InlineData("((=> (a & more) more) 1 2 3)", "(2 3)")]
    [InlineData("((=> x (define y x) (+ y 1)) 1)", "2")] // more than one body form
    [InlineData("(map (=> x (+ x 1)) '(1 2))", "(2 3)")]
    [InlineData("(let (n 3) ((=> x (+ x n)) 1))", "4")]
    [InlineData("(macroexpand-1 '(=> x x))", "(lambda (x) x)")]
    public void Works(string source, string expected) => Assert.Equal(expected, Eval(source));
}
