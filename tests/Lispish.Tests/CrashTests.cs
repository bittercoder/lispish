namespace Lispish.Tests;

// Mistakes that used to end the process, or print the insides of Lispish. Runs alone, as kept source is shared.
[TestClass(DisableParallelization = true)]
public sealed class CrashTests
{
    private static string Rendered(string source)
    {
        using var own = new Evaluator();
        return DiagnosticRenderer.Render(Assert.ThrowsAny<EvalException>(() => own.EvalAll(source)));
    }

    private static string Result(string source)
    {
        using var own = new Evaluator();
        return own.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("5", "5", "an Integer")]
    [InlineData("\"x\"", "\"x\"", "a String")]
    [InlineData("nil", "nil", "nil")]
    public void Swap_given_something_to_set_says_it_takes_a_function(string written, string shown, string kind)
    {
        var caret = new string('^', written.Length);
        Assert.Equal(
            $"""
            error: Type mismatch
              ┌─ input:2:10
              │
            2 │ (swap! a {written})
              │          {caret} this is {kind}

            The swap! function expects this argument to be of this type:

                Function

            But this argument has this value:

                {shown}

            swap! calls the function with the atom's value. To set the atom to {shown}, use reset!.
            """.ReplaceLineEndings("\n"),
            Rendered($"(define a (atom 1))\n(swap! a {written})"));
    }

    [Theory]
    [InlineData("(str (lambda (x) x))", "\"#<function>\"")]
    [InlineData("(str (atom 1))", "\"#<atom 1>\"")]
    public void A_value_is_written_as_Lispish_wherever_it_is_made_text(string source, string expected) =>
        Assert.Equal(expected, Result(source));

    [Theory]
    [InlineData("(define a (atom nil))\n(reset! a a)\n(str a)", "\"#<atom #<atom ...>>\"")]
    [InlineData("(define a (atom nil))\n(define b (atom a))\n(reset! a b)\n(str a)", "\"#<atom #<atom #<atom ...>>>\"")]
    public void An_atom_that_holds_itself_can_be_written(string source, string expected) =>
        Assert.Equal(expected, Result(source));
}
