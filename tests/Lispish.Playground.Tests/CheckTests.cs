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
        Assert.Contains("Integer", found.Message);
    }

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
        Assert.Contains("(defn f [(n :type Integer)] n)", hover.Markdown);
        Assert.Equal("f", source.Substring(hover.Start, hover.Length));
    }

    [Fact]
    public void Nothing_is_said_of_a_bracket() => Assert.Null(_checker.Hover("(+ 1 2)", 0));
}
