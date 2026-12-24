using Lispish;

namespace Lispish.Tests;

/// <summary>How a frame is shown: the ruled plain text, and the table bundle that a page draws.</summary>
public class FrameDisplayTests
{
    private const string Require = "(require lispish.frames :as f)\n";
    private const string People = "(define people (f/columns :name #(\"ann\" \"bob\") :age #(41 nil)))\n";

    private static Display Show(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.DisplayOf(evaluator.EvalAll(Require + People + source))!;
    }

    private static string Table(string source) => Show(source).Bundle.Single(e => e.Key == "application/x-lispish-table").Value;

    private static string Lines(params string[] lines) => string.Join("\n", lines);

    [Fact]
    public void AFrameIsDisplayedAsATable()
    {
        var shown = Show("people");
        Assert.Equal(["text/plain", "application/x-lispish-table"], shown.Bundle.Select(e => e.Key));
        Assert.Null(shown.UpdateId);
    }

    [Fact]
    public void ThePlainTextIsRuledWithTypesAndTheShape() =>
        Assert.Equal(Lines(
            "┌────────┬─────┐",
            "│ name   │ age │",
            "│ string │ int │",
            "├────────┼─────┤",
            "│ ann    │  41 │",
            "│ bob    │ nil │",
            "└────────┴─────┘",
            "2 rows, 2 columns"), Show("people").PlainText);

    [Fact]
    public void TheBundleHasTheColumnsTypesRowsAndTotal() =>
        Assert.Equal("""{"columns":["name","age"],"types":["string","int"],"rows":[["ann",41],["bob",null]],"total":2}""",
            Table("people"));

    [Fact]
    public void CellsAreWrittenByType()
    {
        const string frame = """
            (f/columns :d #(1.5 2.0) :m #(1.50M nil) :b #(true false)
                       :day (list (new System.DateOnly 2026 12 24) (new System.DateOnly 2026 1 2))
                       :at (list (new System.DateTime 2026 12 24 13 5 0) (new System.DateTime 2026 12 24))
                       :big #(9007199254740993 1) :any (list :x #(1 "a")))
            """;
        Assert.Contains("""[1.5,"1.50",true,"2026-12-24","2026-12-24 13:05:00","9007199254740993",":x"]""", Table(frame));
        Assert.Contains("""["2.0",null,false,"2026-01-02","2026-12-24",1,"#(1 \"a\")"]""", Table(frame));
    }

    [Fact]
    public void NumbersAreOnTheRightAndControlCharactersAreEscapedAndLongCellsCut()
    {
        var text = Show("""(f/columns :text (list "a\nb" (new System.String #\x 60)) :n #(1 100))""").PlainText;
        Assert.Contains("│ a\\nb", text);
        Assert.Contains(new string('x', 39) + "… │ 100 │", text);
        Assert.Contains("│   1 │", text);
    }

    [Fact]
    public void WideCharactersKeepTheRulesStraight() =>
        Assert.Contains("│ 日本   │", Show("""(f/columns :name #("日本" "abcdef"))""").PlainText);

    [Fact]
    public void OnlyTheFirstFiftyRowsAreShown()
    {
        var shown = Show("(f/columns :n (range 0 12000))");
        Assert.EndsWith("showing 50 of 12,000 rows, 1 column", shown.PlainText);
        Assert.Equal(50 + 6, shown.PlainText.Split('\n').Length);
        var table = shown.Bundle[1].Value;
        Assert.EndsWith("[49]],\"total\":12000}", table);
    }

    [Fact]
    public void ShowFrameTakesALimit()
    {
        Assert.EndsWith("showing 1 of 2 rows, 2 columns", Show("(show-frame people :limit 1)").PlainText);
        Assert.EndsWith("2 rows, 2 columns", Show("(show-frame people :limit nil)").PlainText);
        Assert.Contains("\"rows\":[],\"total\":2", Show("(show-frame people :limit 0)").Bundle[1].Value);
    }

    [Theory]
    [InlineData("(show-frame 1)", "show-frame: expected a frame, but was given 1")]
    [InlineData("(show-frame people :limit -1)", "show-frame: :limit is a number of rows, or nil for all, but was given -1")]
    [InlineData("(show-frame people :rows 1)", "show-frame: there is no option :rows; the options are :limit")]
    [InlineData("(show-frame people :limit)", "show-frame takes a frame, then options in pairs")]
    public void ShowFrameSaysWhatIsWrong(string source, string expected) =>
        Assert.Contains(expected, Assert.Throws<EvalException>(() => Show(source)).Message);

    [Fact]
    public void AFrameWithNoColumnsIsOnlyItsShape() =>
        Assert.Equal("0 rows, 0 columns", Show("(f/columns)").PlainText);

    [Fact]
    public void ShowTableIsGone()
    {
        using var evaluator = new Evaluator();
        Assert.Throws<EvalException>(() => evaluator.EvalAll("(show-table #(\"a\") #())"));
    }
}
