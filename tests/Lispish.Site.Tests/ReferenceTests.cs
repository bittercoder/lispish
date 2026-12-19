namespace Lispish.Site.Tests;

/// <summary>The reference of all the names is complete, and what lays it out says so when it is not.</summary>
public sealed class ReferenceTests
{
    private static readonly string Source = Path.Combine(Root(), "site");

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Lispish.slnx"))) folder = folder.Parent!;
        return folder.FullName;
    }

    private static readonly IReadOnlyList<ReferenceEntry> Entries = new Evaluator().Reference();

    private static readonly IReadOnlyList<Page> Pages =
        ReferenceBuilder.Pages(File.ReadAllText(Path.Combine(Source, "reference.txt")), Entries);

    private static ReferenceEntry Entry(string name, string kind) => new(name, kind, $"({name})", "Does it.", null, null, null);

    [Fact]
    public void EveryNameHasAnEntryOnAChapterPage()
    {
        var headings = Pages.Skip(1).SelectMany(p => p.Entries.Skip(1).Select(e => e.Heading)).ToList(); // the first is the title
        // A record type and its constructor share a heading, so the count is of entries, not of different names.
        Assert.Equal(Entries.Count, headings.Count);
        Assert.Empty(Entries.Select(e => e.Name).Except(headings));
    }

    [Fact]
    public void TheIndexLinksToEveryEntry()
    {
        var index = Pages[0];
        var chapters = Pages.Skip(1).ToList();
        Assert.Equal("reference/index.md", index.Path);
        // the index's own headings are not entries, and each name is linked from its row of the table
        var rows = System.Text.RegularExpressions.Regex.Matches(index.Body, "<td><a href=\"[^\"]+#[^\"]+\">").Count;
        Assert.Equal(Entries.Count, rows);
        Assert.Equal(chapters.Count, index.Links.Distinct().Count());
        // docs.js makes each row of it a link as a whole
        Assert.Contains("<div class=\"reference-names\">", index.Body);
        Assert.Contains("</table>\n</div>", index.Body);
    }

    [Fact]
    public void AMacroShowsItsExpansionAndAFunctionOfLispishItsDefinition()
    {
        var control = Pages.Single(p => p.Path == "reference/control-flow-and-binding.md");
        Assert.Contains("expands to", control.Body);
        Assert.Contains("<summary>Definition</summary>", control.Body);
        var specialForms = Pages.Single(p => p.Path == "reference/special-forms.md");
        Assert.DoesNotContain("<summary>Definition</summary>", specialForms.Body);
    }

    [Fact]
    public void AnAnchorIsOneThatAnyParserTakes()
    {
        Assert.Equal("when", ReferenceBuilder.Slug("when"));
        Assert.Equal("empty_q", ReferenceBuilder.Slug("empty?"));
        Assert.Equal("op--_gt", ReferenceBuilder.Slug("->"));
        Assert.Equal("op-_plus", ReferenceBuilder.Slug("+"));
        Assert.Equal("op-_starargs_star", ReferenceBuilder.Slug("*args*"));
    }

    [Fact]
    public void ANameThatIsOnNoChapterIsAnError()
    {
        var error = Assert.Throws<SiteException>(() =>
            ReferenceBuilder.Pages("[One]\nnames: a", [Entry("a", "function"), Entry("b", "function")]));
        Assert.Contains("does not place: b (function)", error.Message);
    }

    [Fact]
    public void ANameThatIsOnTwoChaptersIsAnError()
    {
        var error = Assert.Throws<SiteException>(() =>
            ReferenceBuilder.Pages("[One]\nnames: a\n[Two]\nnames: a", [Entry("a", "function")]));
        Assert.Contains("a is on One and Two", error.Message);
    }

    [Fact]
    public void ANameListedThatTheLanguageLacksIsAnError()
    {
        var error = Assert.Throws<SiteException>(() =>
            ReferenceBuilder.Pages("[One]\nnames: a gone", [Entry("a", "function")]));
        Assert.Contains("lists gone", error.Message);
    }

    [Fact]
    public void ATypeAndTheFunctionThatMakesOneAreBothThere()
    {
        var pages = ReferenceBuilder.Pages("[Functions]\nnames: int\n[Types]\nkind: built-in-type",
            [Entry("int", "built-in-type"), Entry("int", "function")]);
        Assert.Equal(["int"], pages.Single(p => p.Path == "reference/functions.md").Entries.Skip(1).Select(e => e.Heading));
        Assert.Equal(["int"], pages.Single(p => p.Path == "reference/types.md").Entries.Skip(1).Select(e => e.Heading));
    }

    [Fact]
    public void ShownCodeIsColouredAndFramedButNotRun()
    {
        var page = Page.Parse("a.md", "# T\n\n```lisp show\n(define x \"s\") ; note\n```\n");
        Assert.Contains("<div class=\"lispish-code\"><pre><code>", page.Body);
        Assert.Contains("class=\"lispish-string\"", page.Body);
        Assert.Contains("class=\"lispish-comment\"", page.Body);
        Assert.Empty(page.Examples);
    }

    [Fact]
    public void EveryCodeBlockOfTheReferenceIsShownColoured()
    {
        Assert.All(Pages.Skip(1), page => Assert.DoesNotContain("<pre><code class=\"language-lisp\">", page.Body));
    }
}
