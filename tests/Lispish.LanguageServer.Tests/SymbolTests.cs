using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class SymbolTests
{
    private const string Uri = "file:///a.lsp";

    private const string Source = """
        ; constants
        (define pi 3.14)

        (define (square x)
          (* x x))

        (defrecord point (x y))
        (defmacro twice (x) `(do ,x ,x))
        (square 4)
        """;

    private static TestClient Open(string text)
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client;
    }

    private static JsonObject At(int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(Uri),
        ["position"] = TestClient.Position(line, character)
    };

    [Fact]
    public void ListsTheTopLevelDefinitions()
    {
        using var client = Open(Source);
        var symbols = client.Request("textDocument/documentSymbol", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!.AsArray();
        Assert.Equal(["pi", "square", "point", "twice"], symbols.Select(s => (string?)s!["name"]));
        Assert.Equal([13, 12, 23, 12], symbols.Select(s => (int?)s!["kind"])); // variable, function, struct, function
    }

    [Fact]
    public void ASymbolsRangeCoversItsFormAndItsSelectionTheName()
    {
        using var client = Open(Source);
        var square = client.Request("textDocument/documentSymbol", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]![1]!;
        Assert.Equal(3, (int?)square["range"]!["start"]!["line"]);
        Assert.Equal(4, (int?)square["range"]!["end"]!["line"]);
        Assert.Equal(10, (int?)square["range"]!["end"]!["character"]);
        Assert.Equal(3, (int?)square["selectionRange"]!["start"]!["line"]);
        Assert.Equal(9, (int?)square["selectionRange"]!["start"]!["character"]);
        Assert.Equal(15, (int?)square["selectionRange"]!["end"]!["character"]);
    }

    [Fact]
    public void ADocumentThatDoesNotParseHasNoSymbols()
    {
        using var client = Open("(define x");
        var symbols = client.Request("textDocument/documentSymbol", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!;
        Assert.Empty(symbols.AsArray());
    }

    [Fact]
    public void GoesToTheDefinitionOfAName()
    {
        using var client = Open(Source);
        var location = client.Request("textDocument/definition", At(8, 3))["result"]!; // in (square 4)
        Assert.Equal(Uri, (string?)location["uri"]);
        Assert.Equal(3, (int?)location["range"]!["start"]!["line"]);
        Assert.Equal(9, (int?)location["range"]!["start"]!["character"]);
    }

    [Fact]
    public void ANameWithNoDefinitionHasNoLocation()
    {
        using var client = Open(Source);
        Assert.Null(client.Request("textDocument/definition", At(0, 3))["result"]); // in a comment
        Assert.Null(client.Request("textDocument/definition", At(6, 3))["result"]); // the defrecord keyword
    }
}
