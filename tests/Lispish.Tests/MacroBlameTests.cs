using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class MacroBlameTests
{
    private static string Shown(string source)
    {
        using var own = new Evaluator();
        return DiagnosticRenderer.Render(Assert.ThrowsAny<EvalException>(() => own.EvalAll(source)));
    }

    private static (int Line, int Column, string? Label) At(string source)
    {
        using var own = new Evaluator();
        var diagnostic = Assert.ThrowsAny<EvalException>(() => own.EvalAll(source)).Diagnostic;
        return (diagnostic.Primary!.At.Line, diagnostic.Primary.At.Column, diagnostic.Primary.Text);
    }

    [Fact]
    public void A_macro_blames_what_was_written_for_its_parameter() =>
        Assert.Equal(
            """
            error: Bad argument
              ┌─ input:2:4
              │
            2 │ (m 5)
              │    ^ this is an Integer

            The m macro expects this argument to be:

                a symbol

            But this argument has this value:

                5
            """.ReplaceLineEndings("\n"),
            Shown("(defmacro m (x) (check-arg x (symbol? x) \"a symbol\") x)\n(m 5)"));

    [Theory]
    [InlineData("(defmacro m ((a b)) (check-arg b (symbol? b) \"a name\") b)\n(m (x 5))", 7)]
    [InlineData("(defmacro m (& body) (check-arg body false \"nothing\"))\n(m 5)", 4)]
    [InlineData("(defmacro m (a & body) (check-arg body false \"nothing\" :item 1))\n(m 1 2 3)", 8)]
    public void Parts_of_a_pattern_and_the_rest_can_be_blamed(string source, int column) =>
        Assert.Equal((2, column), (At(source).Line, At(source).Column));

    [Theory]
    [InlineData("(defmacro m (x) (raise-error \"m: expected a name\"))\n(m 5)")]
    [InlineData("(defmacro m (x) (throw (new System.ArgumentException \"m wants a name\")))\n(m 5)")]
    [InlineData("(define (check x) (raise-error \"m: expected a name\"))\n(defmacro m (x) (check x))\n  (m 5)")]
    public void What_a_macro_raises_is_shown_at_its_call(string source)
    {
        var (line, column, label) = At(source);
        Assert.Equal((source.Split('\n').Length, source.Split('\n')[^1].IndexOf('(') + 1), (line, column));
        Assert.Equal("the macro m refused this", label);
    }

    [Fact]
    public void A_fault_in_the_macro_itself_is_shown_in_it() =>
        Assert.Equal((1, 26), (At("(defmacro bad (x) (first 5))\n(bad 1)").Line, At("(defmacro bad (x) (first 5))\n(bad 1)").Column));

    [Fact]
    public void A_pattern_within_a_pattern_underlines_what_did_not_match() =>
        Assert.Equal((2, 4, "m takes (a b) here, and this has 1"), At("(defmacro m ((a b)) a)\n(m (1))"));

    [Fact]
    public void Code_that_fails_in_an_expansion_says_how_to_see_it() =>
        Assert.Equal(
            """
            error: Type mismatch (in expansion of bad)
              ┌─ input:2:1
              │
            2 │ (bad 1)
              │ ^^^^^^^ in the code that bad makes of this

            The + function expects arguments of this type:

                Number

            But it was given this value:

                "a"

            (macroexpand-1 '(bad ...)) shows the code that was made.
            """.ReplaceLineEndings("\n"),
            Shown("(defmacro bad (x) `(+ ,x \"a\"))\n(bad 1)"));
}
