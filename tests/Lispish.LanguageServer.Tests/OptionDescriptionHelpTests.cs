using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class OptionDescriptionHelpTests
{
    private const string Uri = "file:///a.lsp";

    private const string Source = "(defn connect \"Connects.\" [host &key (port 80 \"the port to use\")] (list host port))\n(connect \"a\")";

    [Fact]
    public void HoverShowsTheDescriptionsAndNothingIsReported()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, Source);

        var hover = client.Request("textDocument/hover", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(1, 2)
        })["result"]!.ToJsonString();

        Assert.Contains("the port to use", hover);
        Assert.Empty(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray());
    }
}
