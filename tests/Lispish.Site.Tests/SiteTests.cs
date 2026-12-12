namespace Lispish.Site.Tests;

public sealed class SiteTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lispish-site").FullName;

    private string Source => Path.Combine(_root, "pages");
    private string Output => Path.Combine(_root, "out");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Put(string path, string text)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(Output, path));

    private void TwoPages()
    {
        Put("pages/nav.txt", "# The order of the pages\nindex.md\n\nguide/a.md\n");
        Put("pages/index.md", "# Home\n\n[A](guide/a.md)\n");
        Put("pages/guide/a.md", "# A & B\n\n```lisp\n1\n```\n");
    }

    [Fact]
    public void Pages_AreLoadedInTheOrderTheNavigationGives()
    {
        TwoPages();
        Assert.Equal(["index.md", "guide/a.md"], SiteBuilder.Load(Source).Select(page => page.Path));
    }

    [Fact]
    public void EveryPage_HasTheNavigation_WithRelativeLinks()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        Assert.Contains("<a href=\"index.html\" aria-current=\"page\">Home</a>", Read("index.html"));
        Assert.Contains("<a href=\"guide/a.html\">A &amp; B</a>", Read("index.html"));
        Assert.Contains("<a href=\"../index.html\">Home</a>", Read("guide/a.html"));
        Assert.Contains("href=\"../site.css\"", Read("guide/a.html"));
        Assert.True(File.Exists(Path.Combine(Output, "site.css")));
    }

    [Fact]
    public void OnlyPagesWithExamples_LoadTheScript()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        Assert.DoesNotContain("<script", Read("index.html"));
        Assert.Contains("from '../lispish-example.js'", Read("guide/a.html"));
        Assert.Contains("href=\"../lispish-example.css\"", Read("guide/a.html"));
    }

    // A module's address has to start with ./ or ../, or the browser does not take it to be an address.
    [Fact]
    public void APageAtTheTop_ImportsTheScriptByARelativeAddress()
    {
        TwoPages();
        Put("pages/index.md", "# Home\n\n```lisp\n1\n```\n");
        SiteBuilder.Build(Source, Output);

        Assert.Contains("from './lispish-example.js'", Read("index.html"));
    }

    [Fact]
    public void APageWithTheRepl_LoadsItsScriptAndStyles()
    {
        TwoPages();
        Put("pages/guide/a.md", "# A\n\n<div class=\"lispish-repl\"></div>\n");
        SiteBuilder.Build(Source, Output);

        var page = Read("guide/a.html");
        Assert.Contains("<div class=\"lispish-repl\"></div>", page);
        Assert.Contains("from '../lispish-repl.js'", page);
        Assert.Contains("href=\"../lispish-example.css\"", page);
        Assert.Contains("href=\"../lispish-repl.css\"", page);
        Assert.DoesNotContain("lispish-example.js", page);
    }

    [Fact]
    public void TheRuntime_IsCopiedBesideThePages_LessWhatIsNotServed()
    {
        TwoPages();
        Put("runtime/_framework/dotnet.js", "js");
        Put("runtime/_framework/dotnet.js.br", "br");
        Put("runtime/lispish-example.js", "js");
        Put("runtime/example.html", "try");

        SiteBuilder.Build(Source, Output, Path.Combine(_root, "runtime"));

        Assert.Equal("js", Read("_framework/dotnet.js"));
        Assert.Equal("js", Read("lispish-example.js"));
        Assert.False(File.Exists(Path.Combine(Output, "_framework/dotnet.js.br")));
        Assert.False(File.Exists(Path.Combine(Output, "example.html")));
    }

    [Fact]
    public void BuildingAgain_LeavesNothingFromBefore()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);
        Put("out/old.html", "old");

        SiteBuilder.Build(Source, Output);

        Assert.False(File.Exists(Path.Combine(Output, "old.html")));
    }

    [Fact]
    public void AFolderThatIsNotASite_IsNotEmptied()
    {
        TwoPages();
        Put("out/keep.txt", "mine");

        Assert.Throws<SiteException>(() => SiteBuilder.Build(Source, Output));
        Assert.True(File.Exists(Path.Combine(Output, "keep.txt")));
    }

    [Theory]
    [InlineData("index.md\n", "guide/a.md")]
    [InlineData("index.md\nguide/a.md\ngone.md\n", "gone.md")]
    [InlineData("index.md\nguide/a.md\nindex.md\n", "index.md")]
    public void TheNavigation_ListsEachPageOnce(string nav, string named)
    {
        TwoPages();
        Put("pages/nav.txt", nav);
        Assert.Contains(named, Assert.Throws<SiteException>(() => SiteBuilder.Load(Source)).Message);
    }

    [Fact]
    public void ALinkToAMissingPage_IsRefused()
    {
        TwoPages();
        Put("pages/index.md", "# Home\n\n[x](nowhere.md)\n");
        Assert.Contains("nowhere.md", Assert.Throws<SiteException>(() => SiteBuilder.Load(Source)).Message);
    }
}
