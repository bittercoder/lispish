using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class InlayHintTests
{
    private const string Uri = "file:///a.lsp";

    private static JsonArray Hints(string text, int fromLine = 0, int toLine = 1000, TestClient? client = null)
    {
        var own = client is null;
        client ??= new TestClient();
        try
        {
            if (own) client.Initialize();
            client.Open(Uri, text);
            return client.Request("textDocument/inlayHint", new JsonObject
            {
                ["textDocument"] = TestClient.Uri(Uri),
                ["range"] = new JsonObject { ["start"] = TestClient.Position(fromLine, 0), ["end"] = TestClient.Position(toLine, 0) }
            })["result"]!.AsArray();
        }
        finally
        {
            if (own) client.Dispose();
        }
    }

    [Fact]
    public void TheCapabilityIsAdvertised()
    {
        using var client = new TestClient();
        var result = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!;
        Assert.True((bool?)result["capabilities"]!["inlayHintProvider"]);
    }

    [Fact]
    public void EachArgumentOfAKnownFunctionGetsItsParameterName()
    {
        var hints = Hints("(define (area width height) (* width height))\n(area 3 (+ 1 1))");
        Assert.Equal(["width:", "height:"], hints.Select(h => (string?)h!["label"]));
        Assert.All(hints, h => Assert.Equal(2, (int?)h!["kind"]));
        Assert.All(hints, h => Assert.Equal(1, (int?)h!["position"]!["line"]));
        Assert.Equal([6, 8], hints.Select(h => (int)h!["position"]!["character"]!));
        Assert.All(hints, h => Assert.True((bool?)h!["paddingRight"]));
    }

    [Fact]
    public void AnArgumentThatIsAlreadyTheParametersNameGetsNoHint()
    {
        var hints = Hints("(define (area width height) (* width height))\n(define (f width) (area width 2))");
        Assert.Equal(["height:"], hints.Select(h => (string?)h!["label"]));
    }

    [Fact]
    public void ARestParameterGetsNoHintAndUnknownCallsGetNone()
    {
        var hints = Hints("(define (f a & more) a)\n(f 1 2 3)\n(nothing-known 1 2)\n(if true 1 2)");
        Assert.Equal(["a:"], hints.Select(h => (string?)h!["label"]));
    }

    [Fact]
    public void OnlyHintsInTheRangeAreReturned()
    {
        var hints = Hints("(define (f a) a)\n(f 1)\n(f 2)\n(f 3)", fromLine: 2, toLine: 3);
        Assert.Equal(2, (int?)Assert.Single(hints)!["position"]!["line"]);
    }

    [Fact]
    public void ImportedFunctionsAreHintedToo()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export twice))\n(define (twice amount) (* 2 amount))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        var hints = Hints("(require lib :refer (twice))\n(twice 4)", client: client);
        Assert.Equal(["amount:"], hints.Select(h => (string?)h!["label"]));
    }

    [Fact]
    public void TextThatDoesNotParseHasNoHints() => Assert.Empty(Hints("(define (f a) a)\n(f 1"));
}
