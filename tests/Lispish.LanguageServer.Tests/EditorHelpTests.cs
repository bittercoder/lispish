using System.Text.Json.Nodes;
using Lispish.EditorHelp;

namespace Lispish.LanguageServer.Tests;

public class EditorHelpTests
{
    private const string Uri = "file:///a.lsp";

    [Theory]
    [MemberData(nameof(EditorHelpRows.All), MemberType = typeof(EditorHelpRows))]
    public void The_language_server_offers_them(int index, bool closed)
    {
        var (setup, code, cursor, has, lacks) = EditorHelpRows.Row(index, closed);
        var text = setup + code;
        var offset = setup.Length + cursor;
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);

        var items = client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(
                text[..offset].Count(c => c == '\n'), offset - (text[..offset].LastIndexOf('\n') + 1))
        })["result"]!["items"]!.AsArray().Select(i => (string)i!["label"]!).ToList();

        foreach (var item in has) Assert.Contains(item, items);
        foreach (var item in lacks) Assert.DoesNotContain(item, items);
    }
}
