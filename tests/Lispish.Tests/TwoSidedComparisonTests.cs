using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class TwoSidedComparisonTests
{
    private static string Shown(string source)
    {
        using var own = new Evaluator();
        return DiagnosticRenderer.Render(Assert.Throws<EvalException>(() => own.EvalAll(source)));
    }

    [Fact]
    public void Both_sides_of_a_comparison_of_two_kinds_are_labelled() =>
        Assert.Equal(
            """
            error: Values of different kinds
              ┌─ input:1:21
              │
            1 │ (define (ev n) (= n 0))
              │                   - this is a String
              │                     ^ this is an Integer

            = compares two values of one kind, and was given "x", a String, and 0, an Integer.

            (equals a b) is false for two kinds, and never an error.

            Called from:

                input:2:1, calling ev
            """.ReplaceLineEndings("\n"),
            Shown("(define (ev n) (= n 0))\n(ev \"x\")"));

    [Theory]
    [InlineData("(= 1 1 :a)", "this is an Integer", "this is a Keyword")]
    [InlineData("(/= 1 2 \"a\")", "this is an Integer", "this is a String")]
    [InlineData("(< 1 #\\a)", "this is an Integer", "this is a Character")]
    [InlineData("(< 1.5M 2.5)", "this is a Decimal", "this is a Double")]
    public void Neither_side_is_said_to_be_expected(string source, string first, string second)
    {
        using var own = new Evaluator();
        var diagnostic = Assert.Throws<EvalException>(() => own.EvalAll(source)).Diagnostic;
        Assert.Equal(second, diagnostic.Primary!.Text);
        Assert.Equal(first, Assert.Single(diagnostic.Secondary).Text);
        Assert.Null(diagnostic.Expected);
    }

    [Fact]
    public void A_comparison_through_apply_still_says_both_values() =>
        Assert.Contains("was given 1, an Integer, and \"a\", a String.", Shown("(apply = (list 1 \"a\"))"));
}
