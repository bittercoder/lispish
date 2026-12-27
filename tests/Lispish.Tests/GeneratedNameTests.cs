namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class GeneratedNameTests
{
    [Theory]
    [InlineData("(fn [n] n)")]
    [InlineData("(fn-async [n] n)")]
    public void A_function_taken_out_by_match_is_named_by_the_next_binding(string function)
    {
        using var own = new Evaluator();
        var shown = own.EvalAll($"""
            (defn only [m] (match m [f] f))
            (defn held [m] (match m [f] (list f)))
            (def g (only [{function}]))
            (list g (held [{function}]))
            """).ToSyntax();

        Assert.Equal("(#<function g> (#<function>))", shown);
    }

    [Fact]
    public void A_call_of_a_function_that_a_macro_defines_does_not_show_its_generated_name()
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => own.EvalAll("""
            (defmacro run-it [f] `(do (defn helper# [x#] (~f x#)) (+ 1 (helper# 0))))
            (run-it (fn [n] (first n)))
            """));

        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("calling a function", shown);
        Assert.DoesNotContain("helper__", shown);
    }
}
