using Lispish;

namespace Lispish.Tests;

// Calls of built-ins with exactly two arguments take a shorter route; they must behave exactly as the general one.
public class BinaryCallTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(+ 1 \"a\")", "+: expected a Number, but was given \"a\", a String", 1, 6)]
    [InlineData("\n  (- \"a\" 1)", "-: expected a Number, but was given \"a\", a String", 2, 6)]
    [InlineData("(/ 1 0)", "Division by zero", 1, 1)]
    [InlineData("(< 1 :a)", "<: cannot compare 1 with :a", 1, 6)]
    [InlineData("(+ 9223372036854775807 1.0 (/ 1 0))", "Division by zero", 1, 28)]
    public void ErrorsInTwoArgumentCallsReportThePlace(string source, string message, int line, int column)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.StartsWith(message, error.Detail);
        Assert.Equal(new SourcePosition(line, column), error.Position);
    }

    [Theory]
    [InlineData("(+ 1 2)", "3")]
    [InlineData("(< 1 2)", "true")]
    [InlineData("(= 1 1.0)", "true")]
    [InlineData("(>= 1 2)", "false")]
    [InlineData("(<= 1/2 0.5)", "true")]
    [InlineData("(def + -) (+ 5 2)", "3")] // a redefined name is called, not the original
    [InlineData("(defn f [g] (g 1 2)) (f *)", "2")]
    public void TwoArgumentCallsGiveTheSameResults(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void ArgumentsAreStillEvaluatedLeftToRight() =>
        Assert.Equal("(1 2)", Eval("(def log '()) (defn note [x] (def log (cons x log)) x) (list (note 1) (note 2))"));
}
