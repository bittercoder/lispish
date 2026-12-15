using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class HighlightTests
{
    private const string Uri = "file:///a.lsp";

    private static TestClient Open(ReferencesTests.Marked at)
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, at.Text);
        return client;
    }

    [Fact]
    public void HighlightsEveryUseOfALocalNameAndMarksTheDeclarationAsAWrite()
    {
        var at = new ReferencesTests.Marked("(define (f §^x) (+ §x (let (x 1) x)))");
        using var client = Open(at);
        var result = client.Request("textDocument/documentHighlight", ReferencesTests.Params(at))["result"]!.AsArray();
        Assert.Equal(at.Expected, result.Select(h => $"{(int)h!["range"]!["start"]!["line"]!}:{(int)h["range"]!["start"]!["character"]!}"));
        Assert.Equal([3, 2], result.Select(h => (int?)h!["kind"]));
    }

    [Fact]
    public void HighlightsAGlobalWhereverItIsWritten()
    {
        var at = new ReferencesTests.Marked("(define (§square x) x)\n(§^square 2)");
        using var client = Open(at);
        var result = client.Request("textDocument/documentHighlight", ReferencesTests.Params(at))["result"]!.AsArray();
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void HighlightsNothingOffAName()
    {
        var at = new ReferencesTests.Marked("(f ^\"x\")");
        using var client = Open(at);
        Assert.Empty(client.Request("textDocument/documentHighlight", ReferencesTests.Params(at))["result"]!.AsArray());
    }
}
