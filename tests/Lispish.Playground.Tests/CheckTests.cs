namespace Lispish.Playground.Tests;

public class CheckTests
{
    private const string Takes = "(defn f [(n :type Integer)] n)\n";
    private readonly PlaygroundChecker _checker = new();

    [Theory]
    [InlineData("")]
    [InlineData("\n(defn g [x]\n  (+ x 1)")] // still being typed
    public void A_wrong_argument_is_found_where_it_is(string after)
    {
        var source = Takes + "(f \"a\")" + after;

        var found = Assert.Single(_checker.Check(source), p => p.Message.Contains("Integer"));

        Assert.Equal("\"a\"", source.Substring(found.Start, found.Length));
        Assert.Equal("error", found.Severity);
    }

    [Fact]
    public void A_comment_at_the_end_does_not_hide_what_is_wrong() =>
        Assert.Contains(_checker.Check(Takes + "(defn g [x]\n  (f \"a\") ; todo"), p => p.Message.Contains("Integer"));

    [Fact]
    public void All_that_is_said_is_given()
    {
        var message = Assert.Single(_checker.Check("#(1 2 3)"), p => p.Message.Contains("square brackets")).Message;

        Assert.Contains("[1 2 3]", message);
    }

    [Fact]
    public void What_is_missing_at_the_end_is_marked_on_the_last_character() =>
        Assert.All(_checker.Check("(+ 1 2\n"), p => Assert.True(p.Length > 0 && p.Start < 6));

    [Fact]
    public void What_is_still_open_is_said_too() =>
        Assert.Contains(_checker.Check("(+ 1 2"), p => p.Severity == "error");

    [Fact]
    public void Nothing_is_found_in_a_good_program() => Assert.Empty(_checker.Check(Takes + "(println (f 1))"));

    [Fact]
    public void A_fix_gives_the_whole_source_with_the_change_made()
    {
        var found = Assert.Single(_checker.Check("(def total 1)\n(+ totl 1)"));

        Assert.Equal(new PlaygroundFix("Did you mean total?", "(def total 1)\n(+ total 1)"), found.Fixes[0]);
    }

    [Theory]
    [InlineData("(f 1)")]
    [InlineData("(f 1")]
    public void A_name_is_described_where_it_is_hovered(string call)
    {
        var source = Takes + call;

        var hover = _checker.Hover(source, Takes.Length + 1);

        Assert.NotNull(hover);
        Assert.Contains("(defn f [(n :type Integer)]\n```", hover.Markdown);
        Assert.Equal("f", source.Substring(hover.Start, hover.Length));
    }

    [Fact]
    public void A_name_after_an_unfinished_definition_is_described()
    {
        var source = "(defn g [] (println \"a\"\n\n" + Takes + "(f 1)";

        var hover = _checker.Hover(source, source.Length - 3);

        Assert.NotNull(hover);
        Assert.Contains("(defn f [(n :type Integer)]\n```", hover.Markdown);
        Assert.Equal("f", source.Substring(hover.Start, hover.Length));
    }

    [Fact]
    public void Nothing_is_said_of_a_bracket() => Assert.Null(_checker.Hover("(+ 1 2)", 0));

    [Theory]
    [InlineData("(defn area [w h] (* w h))", "w h]", "A parameter.")]
    [InlineData("(defn area [w h] (* w h))", "h))", "A parameter.")]
    [InlineData("(let [total 1] total)", "total)", "A let name.")]
    [InlineData("(defn f [count] (+ count 1))", "count 1", "A parameter.")]
    public void Hover_SaysWhatALocalNameIs(string source, string at, string said)
    {
        var hover = _checker.Hover(source, source.IndexOf(at, StringComparison.Ordinal));

        Assert.NotNull(hover);
        Assert.Contains($"```lispish\n{source}\n```", hover.Markdown);
        Assert.Contains(said, hover.Markdown);
    }
}
