namespace Lispish.Site.Tests;

public class PageTests
{
    private static Page Parse(string markdown, string path = "index.md") => Page.Parse(path, markdown);

    [Fact]
    public void TheTitle_IsTheFirstHeading() => Assert.Equal("The `let` form", Parse("# The \\`let\\` form\n").Title);

    [Fact]
    public void APageWithNoHeading_IsRefused() =>
        Assert.Contains("guide/a.md", Assert.Throws<SiteException>(() => Parse("text", "guide/a.md")).Message);

    [Fact]
    public void ALispFence_IsARunnableExample()
    {
        var page = Parse("# T\n\n```lisp\n(if (< 1 2)\n  \"a\")\n```\n");

        Assert.Contains("<div class=\"lispish-example\"><pre><code>(if (&lt; 1 2)\n  &quot;a&quot;)</code></pre></div>",
            page.Body);
        Assert.Equal([new Example(4, "(if (< 1 2)\n  \"a\")")], page.Examples);
    }

    [Theory]
    [InlineData("lisp no-run")]
    [InlineData("sh")]
    [InlineData("")]
    public void OtherFences_AreOnlyShown(string info)
    {
        var page = Parse($"# T\n\n```{info}\n(serve)\n```\n");

        Assert.Empty(page.Examples);
        Assert.DoesNotContain("lispish-example", page.Body);
        Assert.Contains("(serve)", page.Body);
    }

    [Fact]
    public void AMisspeltOption_IsRefused() => Assert.Contains("index.md:3",
        Assert.Throws<SiteException>(() => Parse("# T\n\n```lisp norun\n1\n```\n")).Message);

    [Theory]
    [InlineData("other.md", "other.html")]
    [InlineData("../a/b.md#part", "../a/b.html#part")]
    [InlineData("#part", "#part")]
    [InlineData("https://example.com/x.md", "https://example.com/x.md")]
    public void LinksToPages_GoToTheirHtml(string link, string expected) =>
        Assert.Contains($"href=\"{expected}\"", Parse($"# T\n\n[x]({link})\n", "guide/a.md").Body);

    [Fact]
    public void ReferenceLinks_AreRewrittenToo() =>
        Assert.Contains("href=\"b.html\"", Parse("# T\n\n[x][b]\n\n[b]: b.md\n").Body);

    [Fact]
    public void ALinkFromTheRoot_IsRefused_AsTheSiteIsInAFolder() =>
        Assert.Throws<SiteException>(() => Parse("# T\n\n[x](/a.md)\n"));

    // So that the two can be put side by side where there is room.
    [Fact]
    public void AnExample_IsPairedWithTheProseSinceTheLastHeadingOrExample()
    {
        var body = Parse("# T\n\nintro\n\n## S\n\nbefore\n\n```lisp\n1\n```\n\nafter\n").Body;

        Assert.Matches("(?s)</h2>\\s*<div class=\"pair\">\\s*<div class=\"prose\">\\s*<p>before</p>\\s*</div>\\s*" +
            "<div class=\"lispish-example\">.*</div>\\s*</div>\\s*<p>after</p>", body);
        Assert.DoesNotContain("<div class=\"prose\">\n<p>intro", body);
    }

    [Fact]
    public void Headings_HaveAnchors() => Assert.Contains("id=\"two-words\"", Parse("# T\n\n## Two words\n").Body);

    // What search looks through: each heading, with the text and the code that follows it, until the next.
    [Fact]
    public void ThePage_IsSplitIntoSearchEntries_ByItsHeadings()
    {
        var page = Parse("# T\n\nintro *text*\n\n## Part one\n\nabout `define`\n\n```lisp\n(define x 1)\n```\n\n### Deeper\n\n- a\n- b\n");

        Assert.Equal(
            [new SearchEntry("t", "T", "intro text", ""),
             new SearchEntry("part-one", "Part one", "about define", "(define x 1)"),
             new SearchEntry("deeper", "Deeper", "a b", "")],
            page.Entries);
    }

    [Fact]
    public void ThePageSections_AreTheHeadingsOfTheSecondLevel() =>
        Assert.Equal([new Section("a", "A"), new Section("b", "B")], Parse("# T\n\n## A\n\n### x\n\n## B\n").Sections);
}
