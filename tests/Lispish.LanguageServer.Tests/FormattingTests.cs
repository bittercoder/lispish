using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class FormattingTests
{
    private const string Uri = "file:///a.lsp";

    private static JsonNode Format(TestClient client) => client.Request("textDocument/formatting", new JsonObject
    {
        ["textDocument"] = TestClient.Uri(Uri),
        ["options"] = new JsonObject { ["tabSize"] = 2, ["insertSpaces"] = true }
    })["result"]!;

    [Fact]
    public void TheCapabilityIsAdvertised()
    {
        using var client = new TestClient();
        var result = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!;
        Assert.Equal(true, (bool?)result["capabilities"]!["documentFormattingProvider"]);
    }

    [Fact]
    public void ReplacesTheWholeDocumentWithTheFormattedText()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(define   x\n 1)\n");
        var edit = Assert.Single(Format(client).AsArray())!;
        Assert.Equal("(define x\n  1)\n", (string?)edit["newText"]);
        Assert.Equal(0, (int?)edit["range"]!["start"]!["line"]);
        Assert.Equal(0, (int?)edit["range"]!["start"]!["character"]);
        Assert.Equal(2, (int?)edit["range"]!["end"]!["line"]); // just past the final line break
        Assert.Equal(0, (int?)edit["range"]!["end"]!["character"]);
    }

    [Fact]
    public void CodeThatIsAlreadyFormattedNeedsNoEdits()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(+ 1 2)\n");
        Assert.Empty(Format(client).AsArray());
    }

    [Fact]
    public void CodeThatDoesNotParseIsLeftAlone()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(+  1");
        Assert.Empty(Format(client).AsArray());
    }

    [Fact]
    public void AnUnknownDocumentIsAnError()
    {
        using var client = new TestClient();
        client.Initialize();
        var response = client.Request("textDocument/formatting", new JsonObject { ["textDocument"] = TestClient.Uri("file:///nope") });
        Assert.Equal(-32602, (int?)response["error"]?["code"]);
    }
}
