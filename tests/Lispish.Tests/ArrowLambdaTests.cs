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
    [InlineData("((fn [x] (* x 10)) 2)", "20")]
    [InlineData("((fn [a b] (+ a b)) 1 2)", "3")]
    [InlineData("((fn [] 5))", "5")]
    [InlineData("((fn [a & more] more) 1 2 3)", "(2 3)")]
    [InlineData("((fn [x] (def y x) (+ y 1)) 1)", "2")] // more than one body form
    [InlineData("(map (fn [x] (+ x 1)) '(1 2))", "(2 3)")]
    [InlineData("(let [n 3] ((fn [x] (+ x n)) 1))", "4")]
    [InlineData("(macroexpand-1 '(fn [x] x))", "(fn [x] x)")]
    public void Works(string source, string expected) => Assert.Equal(expected, Eval(source));
}
