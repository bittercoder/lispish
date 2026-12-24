using Lispish;

namespace Lispish.Tests;

/// <summary>Reading a frame from a Markdown pipe table and writing one as it.</summary>
public class FrameMarkdownTests
{
    private const string Require = "(require lispish.frames :as f)\n";

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + source);
    }

    private static string Eval(string source) => Run(source).ToSyntax();

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Run(source)).Message;

    private static string Parse(string text, string options = "") =>
        $"(f/parse-markdown {new StringValue(text).ToSyntax()} {options})";

    private static string Column(string text, string name, string options = "") =>
        Eval($"(f/column {Parse(text, options)} :{name})");

    private const string Two = """
        # Fruit

        ```
        | not | this |
        |-----|------|
        ```

        | name  | price |
        |:------|------:|
        | apple |  0.50 |
        | pear  |       |

        Text between.

        a | b
        --|--
        1 | 2
        """;

    [Fact]
    public void TheFirstTableIsReadAndCodeIsSkipped()
    {
        Assert.Equal("#<frame 2 rows :name :price>", Eval(Parse(Two)));
        Assert.Equal("#(0.5 nil)", Column(Two, "price"));
    }

    [Fact]
    public void AnotherTableIsChosenByItsNumber() => Assert.Equal("#(2)", Column(Two, "b", ":table 1"));

    [Fact]
    public void EscapesAndBreaksAreRead() =>
        Assert.Equal("#(\"a|b\" \"c\\nd\" \"<br>\" \"e\\\\f\" \"**g**\")",
            Column("| x |\n|---|\n| a\\|b |\n| c<br/>d |\n| \\<br> |\n| e\\\\f |\n| **g** |", "x"));

    [Fact]
    public void ShortRowsAreMissingCells() => Assert.Equal("#(nil 4)", Column("|a|b|\n|-|-|\n|1|\n|3|4|", "b"));

    [Theory]
    [InlineData("no table", "", "f/parse-markdown: there is no table")]
    [InlineData("|a|\n|-|\n", ":table 1", "f/parse-markdown: there is 1 table, so there is no table 1")]
    [InlineData("|a|\n|-|\n|1|2|", "", "f/parse-markdown: line 3 has 2 cells, but the header has 1")]
    [InlineData("|a|\n|-|\n|1|\n|x|", ":types {:a :int}", "f/parse-markdown: line 4, column :a: \"x\" is not of type :int")]
    [InlineData("|a|\n|-|", ":table \"x\"", "f/parse-markdown: :table is the number of a table, counting from 0")]
    public void WhatIsWrongIsSaidWithItsLine(string text, string options, string expected) =>
        Assert.Contains(expected, Fails(Parse(text, options)));

    [Fact]
    public void ToMarkdownRulesNumbersToTheRightAndEscapes() =>
        Assert.Equal("| name | n |\n| --- | ---: |\n| a\\|b<br>\\<c> | 1 |\n|  |  |\n",
            ((StringValue)Run("""(f/to-markdown (f/columns :name #("a|b\n<c>" nil) :n #(1 nil)))""")).Value);

    [Theory]
    [InlineData("(f/columns :i #(1 nil -3) :d #(1.0 0.1 nil) :s #(\"007\" \"a|b\\\\c\\nd <br> \\\\| e\" nil) :b #(true false nil))")]
    [InlineData("(f/columns :only #(nil \"a\" nil) \"two words\" #(1 2 3))")]
    public void AFrameComesBackFromItsMarkdown(string frame)
    {
        var source = $"(define one {frame})\n(define two (f/parse-markdown (f/to-markdown one)))\n";
        Assert.Equal(Eval(source + "(map identity (f/schema one))"), Eval(source + "(map identity (f/schema two))"));
        Assert.Equal(Eval(source + "(map identity one)"), Eval(source + "(map identity two)"));
    }

    [Fact(Timeout = 30_000)]
    public async Task HostileTextDoesNotHang() => await Task.Run(() =>
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Require);
        evaluator.EvalAll("(define pipes (new System.String #\\| 1000000))");
        evaluator.EvalAll("(f/parse-markdown (str pipes \"\\n\" \"|-|\\n\" \"|a|\\n|-|\\n\" (new System.String #\\\\ 1000000)))");
    }, TestContext.Current.CancellationToken);
}
