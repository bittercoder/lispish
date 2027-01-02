namespace Lispish.Site.Tests;

/// <summary>What the site has for agents: a Markdown file for each page, an index of them and a list of the names.</summary>
public sealed class AgentDocsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lispish-site").FullName;

    private string Source => Path.Combine(_root, "pages");
    private string Output => Path.Combine(_root, "out");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Put(string path, string text)
    {
        var full = Path.Combine(Source, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(Output, path)).ReplaceLineEndings("\n");

    [Fact]
    public void EachPage_IsAlsoWrittenAsMarkdown()
    {
        Put("nav.txt", "index.md\n");
        Put("index.md", "# Home {#top}\n\n<div class=\"x\">\n\n## [Learn](learn.html)\n\n</div>\n\n`(<! ch)` takes `#<pid 1>`.\n\n```lisp no-run\n(serve)\n```\n");
        SiteBuilder.Build(Source, Output);

        Assert.Equal(
            "# Home\n\n## [Learn](learn.html)\n\n`(<! ch)` takes `#<pid 1>`.\n\n```lisp\n(serve)\n```\n",
            Read("index.md"));
        Assert.Contains("type=\"text/markdown\" href=\"index.md\"", Read("index.html"));
    }

    [Fact]
    public void AComparison_IsWrittenAsOneSideAfterTheOther()
    {
        Put("nav.txt", "index.md\n");
        Put("index.md", "# Home\n\n```compare csharp\nvar a = 1;\n---\n(def a 1)\n```\n");
        SiteBuilder.Build(Source, Output);

        Assert.Equal(
            "# Home\n\nC#:\n\n```csharp\nvar a = 1;\n```\n\nLispish:\n\n```lisp\n(def a 1)\n```\n", Read("index.md"));
    }

    [Fact]
    public void LlmsTxt_ListsEveryPageWithItsFirstSentence()
    {
        Put("nav.txt", "index.md\n{lang: Language}\n[Values]\nvalues.md\n");
        Put("index.md", "# Home\n");
        Put("values.md", "# Values\n\nA value is what e.g. a call returns. There are more.\n");
        SiteBuilder.Build(Source, Output);

        var index = Read("llms.txt");
        Assert.StartsWith("# Lispish\n", index);
        Assert.Contains("\n## Language: Values\n\n- [Values](values.md): A value is what e.g. a call returns.\n", index);
    }

    [Fact]
    public void TheNames_AreListedOneToALine()
    {
        var layout = "[All]\nkind: special-form built-in-type\n";
        var list = ReferenceBuilder.NameList(layout,
        [
            new ReferenceEntry("if", "special-form", "(if test then\n  else)", "Chooses. More.", null, null, null)
        ]);

        Assert.Equal(
            "name | kind | call | what it does | entry\nif | special form | (if test then else) | Chooses. | all.md#if\n",
            list);
    }
}
