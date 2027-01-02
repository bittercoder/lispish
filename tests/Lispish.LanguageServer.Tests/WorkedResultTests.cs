using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class WorkedResultTests
{
    private const string Cost = "(defn order-cost [(cups :type Integer)] (* cups 3))\n";

    private static JsonObject At(string uri, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(uri),
        ["position"] = TestClient.Position(line, character)
    };

    private static string Said(TestClient client, string method, string uri, int line, int character) =>
        client.Request(method, At(uri, line, character))["result"]!.ToJsonString();

    [Theory]
    [InlineData("textDocument/hover", "(order-cost 2)", 3)]
    [InlineData("textDocument/signatureHelp", "(order-cost 2)", 12)]
    [InlineData("textDocument/signatureHelp", "(order-cost ", 12)]
    public void Help_shows_what_is_worked_out(string method, string call, int character)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open("file:///a.lsp", Cost + call);
        Assert.Contains("Returns Integer.", Said(client, method, "file:///a.lsp", 1, character));
    }

    [Theory]
    [InlineData("textDocument/hover", 3)]
    [InlineData("textDocument/signatureHelp", 12)]
    public void Help_shows_it_for_a_function_of_another_file(string method, int character)
    {
        using var ws = new TempWorkspace(("shop.lsp", "(module shop (export order-cost))\n" + Cost),
            ("user.lsp", "(require \"shop.lsp\" :refer (order-cost))\n(order-cost 2)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        var uri = ws.UriOf("user.lsp");
        client.Open(uri, File.ReadAllText(Path.Combine(ws.Path, "user.lsp")));
        Assert.Contains("Returns Integer.", Said(client, method, uri, 1, character));
    }
}
