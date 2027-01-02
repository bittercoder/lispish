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

    // A page marked with @ in nav.txt is linked from the top bar, and is not one of the sequence of pages.
    private void ThreePagesWithATool()
    {
        Put("pages/nav.txt", "index.md\n[Guide]\nguide/a.md\n@tool.md\nguide/b.md\n");
        Put("pages/index.md", "# Home\n");
        Put("pages/guide/a.md", "# A\n");
        Put("pages/guide/b.md", "# B\n");
        Put("pages/tool.md", "# The tool\n");
    }

    [Fact]
    public void APageMarkedForTheTopBar_IsLinkedThere_AndNotInTheNavigationOrTheOneBeforeAndAfter()
    {
        ThreePagesWithATool();
        SiteBuilder.Build(Source, Output);

        foreach (var page in new[] { "index.html", "guide/a.html", "guide/b.html" })
        {
            var html = Read(page);
            var header = html[html.IndexOf("<header", StringComparison.Ordinal)..html.IndexOf("</header>", StringComparison.Ordinal)];
            Assert.Contains("class=\"toplink\"", header);
            Assert.Contains("href=\"https://github.com/bittercoder/lispish\"", header);
            Assert.Contains(page.Contains('/') ? "href=\"../tool.html\"" : "href=\"tool.html\"", header);
            var side = html[html.IndexOf("<nav", StringComparison.Ordinal)..html.IndexOf("</nav>", StringComparison.Ordinal)];
            Assert.DoesNotContain("tool.html", side);
        }

        var before = Read("guide/a.html");
        Assert.Contains("rel=\"next\" href=\"../guide/b.html\"", before); // not the tool
        Assert.DoesNotContain("pager", Read("tool.html"));
        Assert.Contains("rel=\"prev\" href=\"../guide/a.html\"", Read("guide/b.html"));
    }

    [Fact]
    public void APageMarkedForTheTopBar_IsStillAPage_WhoseNavigationShowsTheOthers()
    {
        ThreePagesWithATool();
        SiteBuilder.Build(Source, Output);

        var html = Read("tool.html");
        Assert.Contains("guide/a.html", html);
        Assert.Contains("<title>The tool - Lispish</title>", html);
        Assert.Equal(["index.md", "guide/a.md", "tool.md", "guide/b.md"], SiteBuilder.Load(Source).Select(page => page.Path));
    }

    [Fact]
    public void Pages_AreLoadedInTheOrderTheNavigationGives()
    {
        TwoPages();
        Assert.Equal(["index.md", "guide/a.md"], SiteBuilder.Load(Source).Select(page => page.Path));
    }

    [Fact]
    public void WhenExamplesAreRun_ThePagesHoldWhatTheyShowed()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output, run: source =>
            [new Lispish.Playground.PlaygroundOutput(Lispish.Playground.OutputKind.Value, $"ran {source}")]);

        Assert.Contains("<span class=\"lispish-value\">ran 1\n</span>", Read("guide/a.html"));
    }

    [Fact]
    public async Task AnExample_IsRunForWhatItShows()
    {
        var shown = await ExampleRunner.Run("(println \"hi\") (+ 1 2)", TimeSpan.FromSeconds(30));

        Assert.Equal(["Printed:hi\n", "Value:nil", "Value:3"], shown!.Select(o => $"{o.Kind}:{o.Text}"));
    }

    [Fact]
    public async Task AnExample_ThatDoesNotFinish_IsNotShownRun() =>
        Assert.Null(await ExampleRunner.Run("(System.Threading.Thread:Sleep 60000)", TimeSpan.FromMilliseconds(200)));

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

    // Run as the navigation is parsed, so that it is where it was left before the page is painted.
    [Fact]
    public void EveryPage_PutsTheNavigationWhereItWasLeft_AsSoonAsItIsThere()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        foreach (var page in new[] { "index.html", "guide/a.html" })
        {
            var html = Read(page);
            var after = html[(html.IndexOf("</nav>", StringComparison.Ordinal) + "</nav>".Length)..].TrimStart();
            Assert.StartsWith("<script>", after);
            Assert.Contains("lispish-nav-scroll", after[..after.IndexOf("</script>", StringComparison.Ordinal)]);
        }
    }

    [Fact]
    public void ASampleErrorHasItsFrameDrawnTheHeightOfTheLine()
    {
        Put("pages/nav.txt", "index.md");
        Put("pages/index.md", "# Home\n\n```text\n  ┌─ a<b\n1 │ x\n```\n");
        SiteBuilder.Build(Source, Output);

        Assert.Contains(
            "<span class=\"lispish-rule lispish-rule-tl\">┌</span><span class=\"lispish-rule lispish-rule-h\">─</span> a&lt;b",
            Read("index.html"));
        Assert.Contains("1 <span class=\"lispish-rule lispish-rule-v\">│</span> x", Read("index.html"));
    }

    [Fact]
    public void OnlyPagesWithExamples_LoadTheScript()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        Assert.DoesNotContain("mountExamples", Read("index.html"));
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
    public void OnlyAPageWithACarousel_LoadsItsScript()
    {
        TwoPages();
        Put("pages/guide/a.md", "# A\n\n<div class=\"carousel\"></div>\n");
        SiteBuilder.Build(Source, Output);

        Assert.Contains("from '../carousel.js'", Read("guide/a.html"));
        Assert.DoesNotContain("carousel.js", Read("index.html"));
        Assert.True(File.Exists(Path.Combine(Output, "carousel.js")));
    }

    [Fact]
    public void APageWithThePlayground_LoadsItsScriptAndStyles()
    {
        TwoPages();
        Put("pages/guide/a.md", "# A\n\n<div class=\"lispish-playground\"></div>\n");
        SiteBuilder.Build(Source, Output);

        var page = Read("guide/a.html");
        Assert.Contains("<div class=\"lispish-playground\"></div>", page);
        Assert.Contains("from '../lispish-playground.js'", page);
        Assert.Contains("href=\"../lispish-example.css\"", page);
        Assert.Contains("href=\"../lispish-repl.css\"", page);
        Assert.Contains("href=\"../lispish-playground.css\"", page);
        Assert.DoesNotContain("lispish-example.js", page);
    }

    [Fact]
    public void TheRuntime_IsCopiedBesideThePages_LessWhatIsNotServed()
    {
        TwoPages();
        Put("runtime/_framework/dotnet.js", "js");
        Put("runtime/_framework/dotnet.js.br", "br");
        Put("runtime/lispish-example.js", "js");

        SiteBuilder.Build(Source, Output, Path.Combine(_root, "runtime"));

        Assert.Equal("js", Read("_framework/dotnet.js"));
        Assert.Equal("js", Read("lispish-example.js"));
        Assert.False(File.Exists(Path.Combine(Output, "_framework/dotnet.js.br")));
    }

    // GitHub Pages lets a browser keep a file for hours, and dotnet.js, which names the files it loads, has no hash in
    // its name. So a deploy was mixed with what a browser had kept, and ran the old runtime.
    [Fact]
    public void EveryFileThatIsLoaded_IsAskedForByAVersionOfTheRuntime()
    {
        TwoPages();
        Put("runtime/_framework/dotnet.js", "js");
        Put("runtime/lispish-client.js",
            "const w = new Worker(new URL('./lispish-worker.js', import.meta.url), { type: 'module' });");
        Put("runtime/lispish-worker.js", "import { x } from './output-limit.js';\nawait import('./_framework/dotnet.js');");
        Put("runtime/output-limit.js", "export const x = 1;");
        Put("runtime/lispish-example.js", "import { createRuntime } from \"./lispish-client.js\";");

        SiteBuilder.Build(Source, Output, Path.Combine(_root, "runtime"));

        var version = System.Text.RegularExpressions.Regex.Match(Read("lispish-worker.js"), @"output-limit\.js\?v=(\w+)'")
            .Groups[1].Value;
        Assert.NotEmpty(version);
        Assert.Contains($"new URL('./lispish-worker.js?v={version}', import.meta.url)", Read("lispish-client.js"));
        Assert.Contains($"import('./_framework/dotnet.js?v={version}')", Read("lispish-worker.js"));
        Assert.Contains($"\"./lispish-client.js?v={version}\"", Read("lispish-example.js"));
        Assert.Contains($"../lispish-example.js?v={version}'", Read("guide/a.html"));
        Assert.Contains($"lispish-example.css?v={version}", Read("guide/a.html"));
        Assert.Contains($"theme.js?v={version}", Read("guide/a.html"));
    }

    [Fact]
    public void TheVersion_ChangesWithTheRuntime()
    {
        TwoPages();
        Put("runtime/_framework/dotnet.js", "one");
        SiteBuilder.Build(Source, Output, Path.Combine(_root, "runtime"));
        var first = Read("guide/a.html");

        Put("runtime/_framework/dotnet.js", "two");
        SiteBuilder.Build(Source, Output, Path.Combine(_root, "runtime"));

        Assert.NotEqual(first, Read("guide/a.html"));
    }

    [Fact]
    public void EveryPage_HasTheLogo_AndTheIcon()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        var page = Read("guide/a.html");
        Assert.Contains("<svg class=\"lispish-logo\"", page);
        Assert.Contains("<link rel=\"icon\" href=\"../favicon.svg\"", page);
        foreach (var file in new[] { "favicon.svg" })
            Assert.True(File.Exists(Path.Combine(Output, file)), file);
        // The shapes are those of brand/logo.svg.
        Assert.Contains("<path class=\"word\" pathLength=\"1\"", page);
        Assert.Contains("--iris:", Read("site.css"));
    }

    [Fact]
    public void Mermaid_IsVendoredWithItsLicence()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        Assert.Contains("MIT License", Read("vendor/mermaid/LICENSE"));
        Assert.True(new FileInfo(Path.Combine(Output, "vendor/mermaid/mermaid.min.js")).Length > 1_000_000);
    }

    // Before the styles are applied, so that a page is not first painted in the other theme.
    [Fact]
    public void TheChosenTheme_IsAppliedBeforeTheStyles_AndCanBeToggled()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        var page = Read("guide/a.html");
        var applied = page.IndexOf("dataset.theme", StringComparison.Ordinal);
        Assert.InRange(applied, 0, page.IndexOf("rel=\"stylesheet\"", StringComparison.Ordinal));
        Assert.Contains("id=\"theme\"", page);
        Assert.Contains("from '../theme.js'", page);
        Assert.True(File.Exists(Path.Combine(Output, "theme.js")));
    }

    [Fact]
    public void TheNavigation_IsGroupedIntoChapters()
    {
        TwoPages();
        Put("pages/nav.txt", "index.md\n[Guides & more]\nguide/a.md\n");
        SiteBuilder.Build(Source, Output);

        Assert.Equal(["", "Guides & more"], SiteBuilder.Load(Source).Select(page => page.Chapter));
        Assert.Contains("<summary><span>Guides &amp; more</span></summary>", Read("index.html"));
    }

    private void Sections()
    {
        Put("pages/nav.txt", "index.md {intro: Intro}\ndocs.md\n{learn: Learn}\n[Basics]\na.md\nb.md\n{data: Data}\nc.md\n");
        Put("pages/index.md", "# Home\n");
        Put("pages/docs.md", "# Docs\n\n<div class=\"cards\">\n<i data-icon=\"learn\"></i><i data-count=\"learn\"></i>\n\n## One\n\n</div>\n");
        foreach (var name in new[] { "a", "b", "c" }) Put($"pages/{name}.md", $"# {name}\n");
    }

    [Fact]
    public void ASection_IsUnfolded_OnlyOnItsOwnPages()
    {
        Sections();
        SiteBuilder.Build(Source, Output);

        var inside = Read("a.html");
        Assert.Contains("data-key=\"Learn\" open>", inside);
        Assert.Contains("data-key=\"Learn/Basics\" open>", inside);
        Assert.Contains("data-key=\"Data\">", inside);
        Assert.Contains(">Intro</a>", inside);
        Assert.DoesNotContain(" open>", Read("index.html"));
    }

    [Fact]
    public void BackAndNext_StayInTheSection_AndGoBackToThePageBeforeIt()
    {
        Sections();
        SiteBuilder.Build(Source, Output);

        Assert.Contains("rel=\"next\" href=\"a.html\"", Read("docs.html"));
        Assert.DoesNotContain("rel=\"next\"", Read("b.html"));
        Assert.Contains("rel=\"prev\" href=\"docs.html\"", Read("c.html"));
    }

    [Fact]
    public void APage_CanShowASectionsIcon_AndHowManyPagesItHas()
    {
        Sections();
        SiteBuilder.Build(Source, Output);

        var page = Read("docs.html");
        Assert.Contains("<span class=\"count\">2 pages</span>", page);
        Assert.DoesNotContain("data-icon", page);
        Assert.DoesNotContain("class=\"toc\"", page);
    }

    [Fact]
    public void APage_CanAskForTheLargeLogo()
    {
        TwoPages();
        Put("pages/index.md", "# Home\n\n<div>\n<i data-logo=\"hero\"></i>\n</div>\n");
        SiteBuilder.Build(Source, Output);

        Assert.Contains("<svg class=\"lispish-logo logo-hero\"", Read("index.html"));
    }

    [Theory]
    [InlineData("index.md\n{nope: Learn}\nguide/a.md\n", "no icon named 'nope'")]
    [InlineData("index.md\n{learn}\nguide/a.md\n", "needs the form {icon: Title}")]
    public void ASectionWrittenWrongly_IsRefused(string nav, string said)
    {
        TwoPages();
        Put("pages/nav.txt", nav);
        Assert.Contains(said, Assert.Throws<SiteException>(() => SiteBuilder.Load(Source)).Message);
    }

    [Theory]
    [InlineData("<i data-icon=\"nope\"></i>", "no icon named 'nope'")]
    [InlineData("<i data-count=\"data\"></i>", "no section of nav.txt has the icon 'data'")]
    [InlineData("<i data-logo=\"small\"></i>", "no logo named 'small'")]
    public void APlaceholderForWhatThereIsNot_IsRefused(string placeholder, string said)
    {
        TwoPages();
        Put("pages/index.md", $"# Home\n\n{placeholder}\n");
        Assert.Contains(said, Assert.Throws<SiteException>(() => SiteBuilder.Load(Source)).Message);
    }

    [Fact]
    public void EveryPage_EndsWithBackAndNext()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        Assert.Contains("<a class=\"next\" rel=\"next\" href=\"guide/a.html\">", Read("index.html"));
        Assert.DoesNotContain("rel=\"prev\"", Read("index.html"));
        Assert.Contains("<a class=\"back\" rel=\"prev\" href=\"../index.html\">", Read("guide/a.html"));
        Assert.DoesNotContain("rel=\"next\"", Read("guide/a.html"));
        Assert.DoesNotContain("contents.html", Read("guide/a.html"));
    }

    // The navigation at the side lists every page, and the one-page view was not practical to keep.
    [Fact]
    public void ThereIsNoContentsPage_OrOnePage_AndTheHeaderDoesNotLinkToThem()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        Assert.False(File.Exists(Path.Combine(Output, "contents.html")));
        Assert.False(File.Exists(Path.Combine(Output, "all.html")));
        Assert.DoesNotContain("all.html", Read("index.html"));
        Assert.DoesNotContain("One page", Read("index.html"));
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

    [Fact]
    public void EveryPage_HasASearchBox_ANavigationToggle_AndTheThemeButton_InTheHeader()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        var page = Read("guide/a.html");
        var header = page[page.IndexOf("<header", StringComparison.Ordinal)..page.IndexOf("</header>", StringComparison.Ordinal)];
        Assert.Contains("id=\"navtoggle\"", header);
        Assert.Contains("type=\"search\"", header);
        Assert.Contains("id=\"theme\"", header);
        Assert.Contains("id=\"results\"", header);
        Assert.Contains("from '../docs.js'", page);
        Assert.True(File.Exists(Path.Combine(Output, "docs.js")));
        Assert.True(File.Exists(Path.Combine(Output, "search.js")));
    }

    // Nothing in the header may appear or move once the page is painted, or it flickers from page to page.
    [Fact]
    public void TheHeader_HasItsPlacesFromTheStart()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        var page = Read("guide/a.html");
        var header = page[page.IndexOf("<header", StringComparison.Ordinal)..page.IndexOf("</header>", StringComparison.Ordinal)];
        Assert.DoesNotContain(" hidden>", header.Replace("aria-label=\"Search results\" hidden>", ""));
        Assert.Contains("viewBox=\"0 0 380 120\" width=\"95\" height=\"30\"", header);
        var after = page[(page.IndexOf("</header>", StringComparison.Ordinal) + "</header>".Length)..].TrimStart();
        Assert.StartsWith("<script>", after);
        Assert.Contains("dataset.mode", after[..after.IndexOf("</script>", StringComparison.Ordinal)]);
    }

    // Before the page is painted, so that a hidden navigation does not flash open.
    [Fact]
    public void TheNavigationState_IsAppliedBeforeTheStyles()
    {
        TwoPages();
        SiteBuilder.Build(Source, Output);

        var page = Read("index.html");
        Assert.InRange(page.IndexOf("dataset.nav", StringComparison.Ordinal), 0,
            page.IndexOf("rel=\"stylesheet\"", StringComparison.Ordinal));
    }

    [Fact]
    public void APage_ListsItsSections_InAnOnThisPageColumn()
    {
        TwoPages();
        Put("pages/guide/a.md", "# A\n\n## Part one\n\n### Deeper\n\n## Part two\n");
        SiteBuilder.Build(Source, Output);

        var page = Read("guide/a.html");
        Assert.Contains("<aside class=\"toc\" aria-label=\"On this page\">", page);
        Assert.Contains("<a href=\"#part-one\">Part one</a>", page);
        Assert.Contains("<a href=\"#part-two\">Part two</a>", page);
        Assert.DoesNotContain("<a href=\"#deeper\">", page);
        Assert.DoesNotContain("class=\"toc\"", Read("index.html"));
    }

    [Fact]
    public void TheSearchIndex_HasEachPageAndSection_WithTheirText()
    {
        TwoPages();
        Put("pages/nav.txt", "index.md\n[Guides]\nguide/a.md\n");
        Put("pages/guide/a.md", "# A & B\n\nintro\n\n## Part one\n\nabout `define`\n\n```lisp\n(def x 1)\n```\n");
        SiteBuilder.Build(Source, Output);

        using var index = System.Text.Json.JsonDocument.Parse(Read("search-index.json"));
        var pages = index.RootElement.GetProperty("pages");
        Assert.Equal(2, pages.GetArrayLength());
        Assert.Equal("guide/a.html", pages[1].GetProperty("url").GetString());
        Assert.Equal("A & B", pages[1].GetProperty("title").GetString());
        Assert.Equal("Guides", pages[1].GetProperty("chapter").GetString());

        var entry = index.RootElement.GetProperty("entries").EnumerateArray()
            .Single(e => e.GetProperty("id").GetString() == "part-one");
        Assert.Equal(1, entry.GetProperty("page").GetInt32());
        Assert.Equal("Part one", entry.GetProperty("heading").GetString());
        Assert.Equal("about define", entry.GetProperty("text").GetString());
        Assert.Equal("(def x 1)", entry.GetProperty("code").GetString());
    }
}
