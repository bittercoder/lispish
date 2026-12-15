using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class DiagnosticsTests
{
    private const string Uri = "file:///a.lsp";

    private static JsonArray Diagnostics(JsonNode published) => published["diagnostics"]!.AsArray();

    [Fact]
    public void WellFormedCodeHasNoDiagnostics()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(+ 1 2)");
        var published = client.Notification("textDocument/publishDiagnostics");
        Assert.Equal(Uri, (string?)published["uri"]);
        Assert.Empty(Diagnostics(published));
    }

    [Fact]
    public void AnUnclosedListIsAnErrorOnItsLine()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(define x 1)\n(+ 1 2");
        var diagnostic = Assert.Single(Diagnostics(client.Notification("textDocument/publishDiagnostics")));
        Assert.Equal(1, (int?)diagnostic!["severity"]);
        Assert.Equal("lispish", (string?)diagnostic["source"]);
        Assert.Contains("missing ')'", (string?)diagnostic["message"]);
        Assert.Equal(1, (int?)diagnostic["range"]!["start"]!["line"]); // lines count from 0
    }

    [Fact]
    public void AStrayCloseBracketIsMarkedWhereItIs()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(+ 1 2))");
        var range = Assert.Single(Diagnostics(client.Notification("textDocument/publishDiagnostics")))!["range"]!;
        Assert.Equal(0, (int?)range["start"]!["line"]);
        Assert.Equal(7, (int?)range["start"]!["character"]); // columns count from 0 too
        Assert.Equal(8, (int?)range["end"]!["character"]);
    }

    [Fact]
    public void ChangingTheTextPublishesAgain()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(+ 1");
        Assert.Single(Diagnostics(client.Notification("textDocument/publishDiagnostics")));
        client.Notify("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = Uri, ["version"] = 2 },
            ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = "(+ 1 2)" })
        });
        Assert.Empty(Diagnostics(client.Notification("textDocument/publishDiagnostics")));
    }

    [Fact]
    public void ClosingADocumentClearsItsDiagnostics()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(+ 1");
        client.Notification("textDocument/publishDiagnostics");
        client.Notify("textDocument/didClose", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) });
        Assert.Empty(Diagnostics(client.Notification("textDocument/publishDiagnostics")));
    }
}
