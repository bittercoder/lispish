using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class CodeLensAndCallHierarchyTests
{
    private const string Uri = "file:///a.lsp";
    private const string Source = "(define (leaf) 1)\n(define (mid) (leaf) (leaf))\n(define (top) (mid) (leaf))\n(define unused-var 3)";

    private static TestClient Open(string text)
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client;
    }

    private static JsonObject At(string uri, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(uri),
        ["position"] = TestClient.Position(line, character)
    };

    [Fact]
    public void BothCapabilitiesAreAdvertised()
    {
        using var client = new TestClient();
        var capabilities = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!;
        Assert.True((bool?)capabilities["codeLensProvider"]!["resolveProvider"]);
        Assert.True((bool?)capabilities["callHierarchyProvider"]);
    }

    // ---- code lens

    [Fact]
    public void EachTopLevelDefinitionGetsALensThatIsNotYetCounted()
    {
        using var client = Open(Source);
        var lenses = client.Request("textDocument/codeLens", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!.AsArray();
        Assert.Equal(4, lenses.Count);
        Assert.All(lenses, l => Assert.Null(l!["command"]));
        Assert.Equal(0, (int?)lenses[0]!["range"]!["start"]!["line"]);
        Assert.Equal(3, (int?)lenses[3]!["range"]!["start"]!["line"]);
    }

    [Theory]
    [InlineData(0, "3 references")]
    [InlineData(1, "1 reference")]
    [InlineData(3, "0 references")]
    public void ResolvingALensCountsTheReferences(int which, string title)
    {
        using var client = Open(Source);
        var lenses = client.Request("textDocument/codeLens", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!.AsArray();
        var resolved = client.Request("codeLens/resolve", lenses[which]!.DeepClone())["result"]!;
        Assert.Equal(title, (string?)resolved["command"]!["title"]);
        Assert.NotNull((string?)resolved["command"]!["command"]);
    }

    [Fact]
    public void TheCountIncludesFilesThatImportTheName()
    {
        using var ws = new TempWorkspace(
            ("lib.lsp", "(module lib (export twice))\n(define (twice x) (* 2 x))\n(twice 1)"),
            ("main.lsp", "(require lib :refer (twice))\n(twice 1)\n(twice 2)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("lib.lsp"), File.ReadAllText(Path.Combine(ws.Path, "lib.lsp")));
        var lenses = client.Request("textDocument/codeLens", new JsonObject { ["textDocument"] = TestClient.Uri(ws.UriOf("lib.lsp")) })["result"]!.AsArray();
        var resolved = client.Request("codeLens/resolve", lenses[0]!.DeepClone())["result"]!;
        Assert.Equal("3 references", (string?)resolved["command"]!["title"]);
    }

    // ---- call hierarchy

    private static JsonNode? Prepare(TestClient client, int line, int character) =>
        client.Request("textDocument/prepareCallHierarchy", At(Uri, line, character))["result"];

    [Fact]
    public void PreparingOnADefinitionOrACallGivesTheFunction()
    {
        using var client = Open(Source);
        var onDefinition = Assert.Single(Prepare(client, 1, 10)!.AsArray())!;
        Assert.Equal("mid", (string?)onDefinition["name"]);
        Assert.Equal(12, (int?)onDefinition["kind"]);
        Assert.Equal(Uri, (string?)onDefinition["uri"]);
        var onCall = Assert.Single(Prepare(client, 2, 15)!.AsArray())!;
        Assert.Equal("mid", (string?)onCall["name"]);
        Assert.Equal(1, (int?)onCall["selectionRange"]!["start"]!["line"]);
    }

    [Fact]
    public void PreparingOnSomethingThatIsNotAFunctionOfTheWorkspaceGivesNothing()
    {
        using var client = Open(Source);
        Assert.Null(Prepare(client, 1, 2)); // define
        Assert.Null(Prepare(client, 1, 20)); // the space between two calls
    }

    [Fact]
    public void IncomingCallsAreGroupedByCaller()
    {
        using var client = Open(Source);
        var item = Prepare(client, 0, 10)!.AsArray()[0]!;
        var incoming = client.Request("callHierarchy/incomingCalls", new JsonObject { ["item"] = item.DeepClone() })["result"]!.AsArray();
        Assert.Equal(["mid", "top"], incoming.Select(c => (string?)c!["from"]!["name"]).Order());
        var mid = incoming.Single(c => (string?)c!["from"]!["name"] == "mid")!;
        Assert.Equal(2, mid["fromRanges"]!.AsArray().Count);
    }

    [Fact]
    public void OutgoingCallsAreGroupedByCallee()
    {
        using var client = Open(Source);
        var item = Prepare(client, 2, 10)!.AsArray()[0]!;
        var outgoing = client.Request("callHierarchy/outgoingCalls", new JsonObject { ["item"] = item.DeepClone() })["result"]!.AsArray();
        Assert.Equal(["leaf", "mid"], outgoing.Select(c => (string?)c!["to"]!["name"]).Order());
        Assert.Single(outgoing.Single(c => (string?)c!["to"]!["name"] == "leaf")!["fromRanges"]!.AsArray());
    }

    [Fact]
    public void CallsAcrossFilesAreFollowed()
    {
        using var ws = new TempWorkspace(
            ("lib.lsp", "(module lib (export twice))\n(define (twice x) (* 2 x))"),
            ("main.lsp", "(require lib :refer (twice))\n(define (run) (twice 2))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("main.lsp"), File.ReadAllText(Path.Combine(ws.Path, "main.lsp")));
        var run = client.Request("textDocument/prepareCallHierarchy", At(ws.UriOf("main.lsp"), 1, 10))["result"]![0]!;
        var outgoing = client.Request("callHierarchy/outgoingCalls", new JsonObject { ["item"] = run.DeepClone() })["result"]!.AsArray();
        var twice = Assert.Single(outgoing)!["to"]!;
        Assert.Equal("twice", (string?)twice["name"]);
        Assert.Equal(ws.UriOf("lib.lsp"), (string?)twice["uri"]);
        var incoming = client.Request("callHierarchy/incomingCalls", new JsonObject { ["item"] = twice.DeepClone() })["result"]!.AsArray();
        var caller = Assert.Single(incoming)!;
        Assert.Equal("run", (string?)caller["from"]!["name"]);
        Assert.Equal(ws.UriOf("main.lsp"), (string?)caller["from"]!["uri"]);
    }
}
