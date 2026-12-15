using Lispish;

namespace Lispish.Tests;

/// <summary>The opt-in Common Lisp layer: <c>#'f</c> in the reader, and the common-lisp module.</summary>
public class CommonLispTests
{
    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(map #'inc '(1 2))", "(2 3)")]
    [InlineData("(apply #'+ '(1 2))", "3")]
    [InlineData("'#'f", "f")]
    public void ASharpQuoteReadsAsTheFunctionItself(string source, string expected) => Assert.Equal(expected, Eval(source));
}
