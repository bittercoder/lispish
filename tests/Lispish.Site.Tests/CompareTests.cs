namespace Lispish.Site.Tests;

/// <summary>A compare fence shows another language beside Lispish, the other on the left, as rows in a table would.</summary>
public class CompareTests
{
    private static string Body(string language, string rows) =>
        Page.Parse("index.md", $"# T\n\n```compare {language}\n{rows}\n```\n", _ => null).Body;

    [Fact]
    public void ASide_IsLabelledWithItsLanguage_AndTheOtherWithLispish()
    {
        var body = Body("csharp", "a + b\n---\n(+ a b)");

        Assert.Contains("<span>C#</span><span>Lispish</span>", body);
    }

    [Fact]
    public void Clojure_IsALanguageToo() =>
        Assert.Contains("<span>Clojure</span><span>Lispish</span>", Body("clojure", "[1 2]\n---\n(f [1 2])"));

    [Fact]
    public void CommonLisp_IsALanguageToo() =>
        Assert.Contains("<span>Common Lisp</span><span>Lispish</span>", Body("commonlisp", "(progn 1)\n---\n(do 1)"));

    [Fact]
    public void TheLispishOfARowThatSaysWhatItGives_IsChecked()
    {
        var page = Page.Parse("index.md",
            "# T\n\n```compare csharp\n1 + 2\n---\n(+ 1 2)\n;=> 3\n===\nx\n---\n(x)\n===\ny\nz\n---\n(println 1)\n;out> 1\n```\n",
            _ => null);

        Assert.Equal([(6, "(+ 1 2)\n;=> 3"), (16, "(println 1)\n;out> 1")],
            page.Compared.Select(example => (example.Line, example.Source)));
    }

    [Fact]
    public void TheLeftIsEscaped_AndBothSidesAreColoured()
    {
        var body = Body("csharp", "$\"a<b>\"\n---\n($ \"a\")");

        Assert.Contains("<pre class=\"compare-other\"><code><span class=\"tok-string\">$&quot;a&lt;b&gt;&quot;</span></code></pre>", body);
        Assert.Contains("<span class=\"lispish-string\">&quot;a&quot;</span>", body);
    }

    [Fact]
    public void ARowIsAnythingBetweenLinesOfThreeEqualsSigns()
    {
        var body = Body("csharp", "x\n---\n(x)\n===\ny\n---\n(y)");

        Assert.Equal(2, body.Split("class=\"compare-row\"").Length - 1);
    }

    [Fact]
    public void ACompare_IsNotAnExampleToRun() =>
        Assert.Empty(Page.Parse("index.md", "# T\n\n```compare csharp\nx\n---\n(x)\n```\n", _ => null).Examples);

    [Theory]
    [InlineData("ruby", "x\n---\n(x)", "index.md:3", "csharp, clojure or commonlisp")]
    [InlineData("csharp", "x\n(x)", "index.md:4", "---")]
    [InlineData("csharp", "x\n---\n(x)\n===\ny", "index.md:8", "---")]
    public void AMistake_IsRefusedWithTheLine(string language, string rows, string line, string said)
    {
        var error = Assert.Throws<SiteException>(() => Body(language, rows));

        Assert.StartsWith(line, error.Message);
        Assert.Contains(said, error.Message);
    }
}
