using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class UnionCaseHelpTests
{
    private const string Uri = "file:///cases.lsp";

    [Theory]
    [InlineData("(defunion Pay (Cash (amount :type Decimal)))\n(Cash ", "(Cash (amount :type Decimal))")]
    [InlineData("(require lispish.results :as results)\n(results/Ok ", "(results/Ok (value :type T))")]
    public void AUnionCaseHasSignatureHelp(string code, string signature)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, code);
        client.Notification("textDocument/publishDiagnostics");
        var lines = code.Split('\n');

        var help = client.Request("textDocument/signatureHelp", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = Uri },
            ["position"] = new JsonObject { ["line"] = lines.Length - 1, ["character"] = lines[^1].Length }
        })["result"];

        Assert.Equal(signature, (string)help!["signatures"]![0]!["label"]!);
    }
}
