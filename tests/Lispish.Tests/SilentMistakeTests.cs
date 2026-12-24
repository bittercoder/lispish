namespace Lispish.Tests;

// Mistakes that used to be taken without a word. Runs alone, as kept source is shared.
[TestClass(DisableParallelization = true)]
public sealed class SilentMistakeTests
{
    private static string Rendered(string source)
    {
        using var own = new Evaluator();
        return DiagnosticRenderer.Render(Assert.ThrowsAny<EvalException>(() => own.EvalAll(source)));
    }

    private static string Lines(string text) => text.ReplaceLineEndings("\n");

    [Fact]
    public void A_defserver_clause_of_an_unknown_kind_is_underlined_with_the_one_meant() => Assert.Equal(
        Lines("""
            error: Unknown clause
              ┌─ input:3:4
              │
            3 │   (cal :get n (reply n n)))
              │    ^^^ defserver has no cal clause

            Did you mean call? The clauses are init, call, tell, info and terminate.
            """),
        Rendered("(defserver counter\n  (init (s) s)\n  (cal :get n (reply n n)))"));

    [Fact]
    public void A_second_init_clause_is_an_error_that_shows_the_first() => Assert.Equal(
        Lines("""
            error: Clause written twice
              ┌─ input:3:3
              │
            2 │   (init () 1)
              │   ----------- the first one
            3 │   (init () 2))
              │   ^^^^^^^^^^^ a second init clause

            Keep one init clause.
            """),
        Rendered("(defserver s\n  (init () 1)\n  (init () 2))"));

    [Theory]
    [InlineData("(init () 1) 5", "defserver: a clause is a list that starts with init, call, tell, info or terminate, not 5")]
    [InlineData("(init () 1) ()", "defserver: a clause is a list that starts with init, call, tell, info or terminate, not ()")]
    [InlineData("(init () 1) (\"call\" :a s 1)", "defserver: a clause is a list that starts with init, call, tell, info or terminate, not (\"call\" :a s 1)")]
    [InlineData("(init) (call :a s (reply 1 s))", "defserver: an init clause is (init (parameter...) body...)")]
    [InlineData("(init () 1) (call :a s)", "defserver: a call clause is (call pattern state body...)")]
    [InlineData("(init () 1) (tell :a)", "defserver: a tell clause is (tell pattern state body...)")]
    [InlineData("(init () 1) (info)", "defserver: an info clause is (info pattern state body...)")]
    [InlineData("(init () 1) (terminate r)", "defserver: a terminate clause is (terminate reason state body...)")]
    [InlineData("(init () 1) (terminate r s 1) (terminate r s 2)", "defserver: there is more than one terminate clause")]
    [InlineData("(init () 1) (call :a 5 (reply 1 2))", "defserver: a call clause takes a name for the state, not 5")]
    public void A_defserver_clause_of_the_wrong_shape_is_an_error(string clauses, string message)
    {
        var said = Rendered($"(defserver s {clauses})");
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => own.EvalAll($"(defserver s {clauses})"));
        Assert.Equal(message, error.Detail);
        Assert.Contains("┌─ input:1:", said);
        Assert.DoesNotContain("%", said);
    }
}
