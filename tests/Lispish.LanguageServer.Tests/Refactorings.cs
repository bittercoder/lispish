using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>The code actions at a place in a document, and what making one of them gives.</summary>
internal static class Refactorings
{
    private const string Uri = "file:///a.lsp";

    public static JsonArray At(string text, int line, int character)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client.Request("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["range"] = new JsonObject
            {
                ["start"] = TestClient.Position(line, character),
                ["end"] = TestClient.Position(line, character)
            },
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() }
        })["result"]!.AsArray();
    }

    public static JsonNode? Titled(this JsonArray actions, string start) =>
        actions.FirstOrDefault(a => ((string)a!["title"]!).StartsWith(start, StringComparison.Ordinal));

    public static string Apply(string text, JsonNode action)
    {
        var lines = text.Split('\n');
        int Offset(JsonNode p) => lines.Take((int)p["line"]!).Sum(l => l.Length + 1) + (int)p["character"]!;
        foreach (var edit in action["edit"]!["changes"]![Uri]!.AsArray().OrderByDescending(e => Offset(e!["range"]!["start"]!)))
            text = text[..Offset(edit!["range"]!["start"]!)] + (string)edit["newText"]! + text[Offset(edit["range"]!["end"]!)..];
        return text;
    }
}
