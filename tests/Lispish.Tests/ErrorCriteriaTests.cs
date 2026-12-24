namespace Lispish.Tests;

/// <summary>That each check derived from the writing-errors skill catches what it is for, and passes a good error.</summary>
public class ErrorCriteriaTests
{
    private const string Source = "(define total 1)\n(+ totl 1)";

    private const string Good =
        """
        error: Unbound symbol
          ┌─ case.lsp:2:4
          │
        2 │ (+ totl 1)
          │    ^^^^ nothing is named totl

        Did you mean total?
        """;

    private static string[] Broken(string output, bool nextStep = true, string source = Source, string? escaped = null) =>
        [.. ErrorCriteria.Check(source, output, ["case.lsp"], nextStep, escaped).Select(v => v.Rule)];

    [Fact]
    public void A_good_error_breaks_no_rule() => Assert.Empty(Broken(Good));

    [Theory]
    [InlineData("nothing is named totl", "%alts needs an operation", "percent-name")]
    [InlineData("nothing is named totl", "see /Users/someone/x.lsp", "absolute-path")]
    [InlineData("nothing is named totl", "in lib/core/flow.lsp", "library-path")]
    [InlineData("nothing is named totl", "see errors.lsp:3", "library-path")]
    [InlineData("nothing is named totl", "this is a System.Int64", "clr-name")]
    [InlineData("nothing is named totl", "InvalidCastException", "clr-name")]
    [InlineData("nothing is named totl", "this is a Lispish.IntValue", "clr-name")]
    [InlineData("nothing is named totl", "this is a value", "clr-name")]
    [InlineData("nothing is named totl", "Value cannot be null. (Parameter 'key')", "dotnet-wording")]
    [InlineData("Did you mean total?", "   at Lispish.Evaluator.Invoke(SExprBase function)", "stack-trace")]
    [InlineData("Did you mean total?", "error: Another\n", "one-error")]
    [InlineData("error: Unbound symbol", "error: map expects (map function list)", "title")]
    [InlineData("error: Unbound symbol", "error: Unbound symbol (in expansion of unless)", "expansion")]
    [InlineData(" nothing is named totl", "", "label")]
    [InlineData("^^^^", "----", "caret")]
    [InlineData("case.lsp:2:4", "other.lsp:2:4", "location")]
    public void A_bad_error_breaks_its_rule(string from, string to, string rule) =>
        Assert.Contains(rule, Broken(Good.Replace(from, to)));

    [Fact]
    public void Saying_nothing_breaks_a_rule() => Assert.Equal(["silent"], Broken(""));

    [Fact]
    public void An_exception_that_gets_out_breaks_a_rule() =>
        Assert.Contains("crash", Broken("", escaped: "System.InvalidCastException: no"));

    [Fact]
    public void An_error_with_no_next_step_breaks_a_rule() => Assert.Contains("next-step", Broken(Good, nextStep: false));

    [Fact]
    public void A_program_that_calls_dotnet_may_be_told_dotnet_type_names() => Assert.Empty(Broken(
        Good.Replace("Did you mean total?", "System.String has no member Lenght. Did you mean Length?"),
        source: "s.Lenght"));

    [Fact]
    public void What_the_program_itself_wrote_is_not_a_leak() => Assert.Empty(Broken(
        Good.Replace("Did you mean total?", "System.Text.StringBuilder has no %x"),
        source: "(new System.Text.StringBuilder \"%x\")"));
}
