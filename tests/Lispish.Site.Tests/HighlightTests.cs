namespace Lispish.Site.Tests;

/// <summary>C# and Clojure are coloured roughly, by what each piece looks like, so that an example is easier to read.</summary>
public class HighlightTests
{
    private static string CSharp(string code) => Highlight.Html("csharp", code);
    private static string Clojure(string code) => Highlight.Html("clojure", code);

    [Theory]
    [InlineData("var x = 1;", "<span class=\"tok-keyword\">var</span> x = <span class=\"tok-number\">1</span>;")]
    [InlineData("// note", "<span class=\"tok-comment\">// note</span>")]
    [InlineData("/* a\nb */", "<span class=\"tok-comment\">/* a\nb */</span>")]
    [InlineData("\"a\\\"b\"", "<span class=\"tok-string\">&quot;a\\&quot;b&quot;</span>")]
    [InlineData("$\"Hi {name}\"", "<span class=\"tok-string\">$&quot;Hi {name}&quot;</span>")]
    [InlineData("'x'", "<span class=\"tok-string\">&#39;x&#39;</span>")]
    [InlineData("new StringBuilder()", "<span class=\"tok-keyword\">new</span> StringBuilder()")]
    [InlineData("List<int> xs", "<span class=\"tok-type\">List</span>&lt;<span class=\"tok-keyword\">int</span>&gt; xs")]
    [InlineData("1.5m", "<span class=\"tok-number\">1.5m</span>")]
    public void CSharp_IsColoured(string code, string html) => Assert.Equal(html, CSharp(code));

    [Fact]
    public void CSharp_AKeywordInsideAWordOrAString_IsLeftAlone() =>
        Assert.Equal("renew <span class=\"tok-string\">&quot;new&quot;</span>", CSharp("renew \"new\""));

    [Theory]
    [InlineData("; note", "<span class=\"tok-comment\">; note</span>")]
    [InlineData("\"a\"", "<span class=\"tok-string\">&quot;a&quot;</span>")]
    [InlineData(":total", "<span class=\"tok-keyword\">:total</span>")]
    [InlineData("(+ 1 2)", "(<span class=\"tok-head\">+</span> <span class=\"tok-number\">1</span> <span class=\"tok-number\">2</span>)")]
    [InlineData("[x1 2M]", "[x1 <span class=\"tok-number\">2M</span>]")]
    [InlineData("\\a", "<span class=\"tok-string\">\\a</span>")]
    public void Clojure_IsColoured(string code, string html) => Assert.Equal(html, Clojure(code));

    [Fact]
    public void CodeIsEscaped_WhateverItHolds() =>
        Assert.Equal("a &lt; b &amp;&amp; c", CSharp("a < b && c"));

    [Fact]
    public void ALanguageItDoesNotKnow_IsOnlyEscaped() =>
        Assert.Equal("&lt;b&gt;", Highlight.Html("xml", "<b>"));

    [Fact]
    public void ACsharpFence_IsColouredOnAPage() => Assert.Contains("<span class=\"tok-keyword\">var</span>",
        Page.Parse("index.md", "# T\n\n```csharp\nvar x = 1;\n```\n", _ => null).Body);

    [Fact]
    public void ACompareFence_IsColouredOnBothSides()
    {
        var body = Page.Parse("index.md", "# T\n\n```compare csharp\nvar x = 1;\n---\n(define x 1)\n```\n", _ => null).Body;

        Assert.Contains("<span class=\"tok-keyword\">var</span>", body);
        Assert.Contains("<span class=\"lispish-head\">define</span>", body);
    }

    [Theory]
    [InlineData("dotnet run --project src/Lispish", "<span class=\"tok-head\">dotnet</span> run <span class=\"tok-type\">--project</span> src/Lispish")]
    [InlineData("cd lispish # in it", "<span class=\"tok-head\">cd</span> lispish <span class=\"tok-comment\"># in it</span>")]
    [InlineData("echo \"a b\" 'c'", "<span class=\"tok-head\">echo</span> <span class=\"tok-string\">&quot;a b&quot;</span> <span class=\"tok-string\">&#39;c&#39;</span>")]
    [InlineData("a | grep -v x", "<span class=\"tok-head\">a</span> | <span class=\"tok-head\">grep</span> <span class=\"tok-type\">-v</span> x")]
    [InlineData("export P=$HOME/x", "<span class=\"tok-head\">export</span> P=<span class=\"tok-number\">$HOME</span>/x")]
    [InlineData("dotnet build -p:LispishFramework=net10.0", "<span class=\"tok-head\">dotnet</span> build <span class=\"tok-type\">-p:LispishFramework=net10.0</span>")]
    public void Shell_IsColoured(string code, string html) => Assert.Equal(html, Highlight.Html("sh", code));

    [Fact]
    public void ARepl_ColoursItsPrompt_ItsInputAsLisp_AndItsOutputPlain()
    {
        var html = Highlight.Html("repl", "lispish> (square 12)\n144");

        Assert.StartsWith("<span class=\"tok-prompt\">lispish&gt;</span> ", html);
        Assert.Contains("<span class=\"lispish-head\">square</span>", html);
        Assert.EndsWith("\n<span class=\"tok-output\">144</span>", html);
    }

    [Theory]
    [InlineData("sh")]
    [InlineData("bash")]
    [InlineData("shell")]
    public void ShellFences_AreColouredOnAPage(string name) => Assert.Contains("<span class=\"tok-head\">ls</span>",
        Page.Parse("index.md", $"# T\n\n```{name}\nls\n```\n", _ => null).Body);

    [Fact]
    public void AReplFence_IsShownInTheFrameOfCode() => Assert.Contains("<div class=\"lispish-code\"><pre><code",
        Page.Parse("index.md", "# T\n\n```repl\nlispish> 1\n1\n```\n", _ => null).Body);

    [Theory]
    [InlineData("{\"a\": \"b\"}", "{<span class=\"tok-head\">&quot;a&quot;</span>: <span class=\"tok-string\">&quot;b&quot;</span>}")]
    [InlineData("[1.5, true, null]", "[<span class=\"tok-number\">1.5</span>, <span class=\"tok-keyword\">true</span>, <span class=\"tok-keyword\">null</span>]")]
    [InlineData("// note", "<span class=\"tok-comment\">// note</span>")]
    public void Json_IsColoured(string code, string html) => Assert.Equal(html, Highlight.Html("json", code));

    [Theory]
    [InlineData("const x = 'a';", "<span class=\"tok-keyword\">const</span> x = <span class=\"tok-string\">&#39;a&#39;</span>;")]
    [InlineData("render(x) // y", "render(x) <span class=\"tok-comment\">// y</span>")]
    public void JavaScript_IsColoured(string code, string html) => Assert.Equal(html, Highlight.Html("js", code));

    [Theory]
    [InlineData("local x = \"a\" -- y", "<span class=\"tok-keyword\">local</span> x = <span class=\"tok-string\">&quot;a&quot;</span> <span class=\"tok-comment\">-- y</span>")]
    public void Lua_IsColoured(string code, string html) => Assert.Equal(html, Highlight.Html("lua", code));

    [Theory]
    [InlineData("json", "1", "tok-number")]
    [InlineData("js", "const a", "tok-keyword")]
    [InlineData("lua", "local a", "tok-keyword")]
    public void TheseFences_AreColouredOnAPage(string language, string code, string cls) => Assert.Contains(cls,
        Page.Parse("index.md", $"# T\n\n```{language}\n{code}\n```\n", _ => null).Body);

    [Fact]
    public void ALispFenceThatIsNotRun_IsColouredAsAnExampleIs_AndIsNoExample()
    {
        var page = Page.Parse("index.md", "# T\n\n```lisp no-run\n(define x 1) ; one\n```\n", _ => null);

        Assert.Contains("<div class=\"lispish-code\"><pre><code>", page.Body);
        Assert.Contains("<span class=\"lispish-head\">define</span>", page.Body);
        Assert.Contains("<span class=\"lispish-comment\">; one</span>", page.Body);
        Assert.DoesNotContain("lispish-example", page.Body);
        Assert.Empty(page.Examples);
    }
}
