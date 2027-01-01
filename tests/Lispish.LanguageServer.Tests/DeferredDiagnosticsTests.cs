using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class DeferredDiagnosticsTests
{
    private const string Uri = "file:///main.lsp";

    [Fact]
    public void A_request_sent_with_an_edit_is_answered_before_the_diagnostics()
    {
        using var client = new TestClient();
        client.Initialize();
        // Long enough that a slow machine still gets the request to the server first.
        client.Server.Settle = TimeSpan.FromSeconds(2);

        client.Open(Uri, "(foo-bar 1)");
        client.Request("textDocument/documentSymbol", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) });

        Assert.False(client.HasNotification("textDocument/publishDiagnostics"));
        Assert.NotEmpty(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray());
    }
}
