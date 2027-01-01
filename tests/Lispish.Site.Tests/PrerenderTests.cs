using Lispish.Playground;

namespace Lispish.Site.Tests;

/// <summary>
/// An example is shown as the browser will show it once it has run it, so that the page is right before the runtime has
/// been loaded and the browser has only to replace what differs.
/// </summary>
public class PrerenderTests
{
    private static string Body(string source, params PlaygroundOutput[] shown) =>
        Page.Parse("index.md", $"# T\n\n```lisp\n{source}\n```\n", _ => shown).Body;

    [Fact]
    public void TheCode_IsColouredAsTheEditorColoursIt() =>
        Assert.Contains("<code><span class=\"lispish-string\">&quot;a&quot;</span></code>", Body("\"a\""));

    [Fact]
    public void WithNothingRun_TheExampleIsAsItWas()
    {
        var page = Page.Parse("index.md", "# T\n\n```lisp\n1\n```\n", _ => null);

        Assert.Contains("<div class=\"lispish-example\"><pre><code>1</code></pre></div>", page.Body);
    }

    [Fact]
    public void AValue_IsShownBelowTheCodeWithItsLineEnd() => Assert.Contains(
        "</pre><pre class=\"lispish-output\" aria-label=\"Output\"><span class=\"lispish-value\">3\n</span></pre></div>",
        Body("(+ 1 2)", new PlaygroundOutput(OutputKind.Value, "3")));

    [Fact]
    public void PrintedPieces_AreJoinedAndAValueStartsOnANewLine() => Assert.Contains(
        "<span class=\"lispish-printed\">ab</span>\n<span class=\"lispish-value\">3\n</span>",
        Body("1",
            new PlaygroundOutput(OutputKind.Printed, "a"), new PlaygroundOutput(OutputKind.Printed, "b"),
            new PlaygroundOutput(OutputKind.Value, "3")));

    [Fact]
    public void AClear_EmptiesWhatWasShown()
    {
        var body = Body("1", new PlaygroundOutput(OutputKind.Value, "1"), new PlaygroundOutput(OutputKind.Clear, ""),
            new PlaygroundOutput(OutputKind.Value, "2"));

        Assert.DoesNotContain(">1\n<", body);
        Assert.Contains("<span class=\"lispish-value\">2\n</span>", body);
    }

    [Fact]
    public void AnErrorWithSpans_IsFramedAndItsRulesAreNamed()
    {
        var error = new PlaygroundOutput(OutputKind.Error, "│ x") { Spans = [new HighlightSpan(2, 1, "label")] };

        Assert.Contains(
            "<span class=\"lispish-error lispish-framed\"><span><span class=\"lispish-rule lispish-rule-v\">│</span> </span>" +
            "<span class=\"lispish-label\">x</span>\n</span>",
            Body("x", error));
    }

    [Fact]
    public void AnErrorWithoutSpans_IsPlainText() => Assert.Contains("<span class=\"lispish-error\">boom\n</span>",
        Body("x", new PlaygroundOutput(OutputKind.Error, "boom")));

    [Fact]
    public void WhatWasShown_IsEncoded() => Assert.Contains("<span class=\"lispish-value\">&lt;b&gt;\n</span>",
        Body("x", new PlaygroundOutput(OutputKind.Value, "<b>")));

    private static PlaygroundOutput Rich(string mime, string payload, string plain, string? id = null) =>
        new(OutputKind.Rich, plain)
        {
            MediaType = mime, UpdateId = id,
            Bundle = new Dictionary<string, string> { ["text/plain"] = plain, [mime] = payload }
        };

    [Fact]
    public void RichOutput_IsAVisualOfItsMediaType_WithItsPayloadEncoded() => Assert.Contains(
        "<pre class=\"lispish-visual\" data-mime=\"text/vnd.mermaid\">graph TD; A--&gt;B</pre>",
        Body("x", Rich("text/vnd.mermaid", "graph TD; A-->B", "graph TD; A-->B")));

    [Fact]
    public void ARichOutputsPlainText_IsWhatThePageShowsBeforeItIsDrawn() => Assert.Contains(
        "<pre class=\"lispish-visual\" data-mime=\"text/html\" data-payload=\"&lt;b&gt;1&lt;/b&gt;\">(1, 2)</pre>",
        Body("x", Rich("text/html", "<b>1</b>", "(1, 2)")));

    [Fact]
    public void RichOutputWithAnId_IsMarkedWithIt_AndReplacesTheEarlierOfThatId()
    {
        var body = Body("x", Rich("text/vnd.mermaid", "one", "one", "g"), Rich("text/vnd.mermaid", "two", "two", "g"));

        Assert.Contains("data-mime=\"text/vnd.mermaid\" data-update-id=\"g\">two</pre>", body);
        Assert.DoesNotContain(">one<", body);
    }

    [Fact]
    public void RichOutputWithoutAPayloadOfItsType_IsShownAsItsText() => Assert.Contains(
        "<span class=\"lispish-rich\">plain\n</span>",
        Body("x", new PlaygroundOutput(OutputKind.Rich, "plain") { MediaType = "text/plain" }));

    [Fact]
    public void APayloadThatStartsWithANewline_KeepsItAcrossTheParsersDroppingOne() => Assert.Contains(
        "data-mime=\"x/y\">\n\nhello</pre>", Body("x", Rich("x/y", "\nhello", "\nhello")));
}
