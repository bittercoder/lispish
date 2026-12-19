using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class HoverAndCompletionTests
{
    private const string Uri = "file:///a.lsp";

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

    private static string? Hover(TestClient client, int line, int character) =>
        (string?)client.Request("textDocument/hover", At(line, character))["result"]?["contents"]?["value"];

    [Fact]
    public void HoveringOnAUseShowsTheDefinitionsSignature()
    {
        using var client = Open("(define (square x)\n  (* x x))\n(square 4)");
        var text = Hover(client, 2, 2);
        Assert.Contains("(define (square x)", text);
        Assert.DoesNotContain("(* x x)", text); // only the first line
    }

    [Fact]
    public void HoveringOnASpecialFormSaysWhatItIs()
    {
        using var client = Open("(if true 1 2)");
        Assert.Contains("special-form", Hover(client, 0, 2));
    }

    [Fact]
    public void HoveringOnASpecialFormShowsHowItIsWrittenAndWhatItDoes()
    {
        using var client = Open("(if true 1 2)");
        var text = Hover(client, 0, 2);
        Assert.Contains("(if test then [else])", text);
        Assert.Contains("Evaluates then if test is true", text);
    }

    [Fact]
    public void HoveringOnABuiltInFunctionShowsItsDoc()
    {
        using var client = Open("(filter odd? (list 1 2))");
        var text = Hover(client, 0, 2);
        Assert.Contains("(filter pred coll)", text);
        Assert.Contains("lazy sequence of the items of coll for which pred is true", text);
    }

    [Fact]
    public void HoveringOnABuiltInFunctionShowsItsKind()
    {
        using var client = Open("(map inc (list 1 2))");
        Assert.Contains("map", Hover(client, 0, 2));
        Assert.Contains("function", Hover(client, 0, 2));
    }

    [Fact]
    public void HoveringOnNothingShowsNothing()
    {
        using var client = Open("(nonsense-name 1) ; comment");
        Assert.Null(Hover(client, 0, 4));
        Assert.Null(Hover(client, 0, 22));
    }

    [Fact]
    public void CompletesTheDocumentsOwnDefinitions()
    {
        using var client = Open("(define (squarer x) x)\n");
        // Typing makes the text unparseable, so the names come from when it last was.
        client.Notify("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = Uri, ["version"] = 2 },
            ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = "(define (squarer x) x)\n(squa" })
        });
        var items = client.Request("textDocument/completion", At(1, 5))["result"]!["items"]!.AsArray();
        var item = Assert.Single(items, i => (string?)i!["label"] == "squarer")!;
        Assert.Equal(1, (int?)item["textEdit"]!["range"]!["start"]!["line"]);
        Assert.Equal(1, (int?)item["textEdit"]!["range"]!["start"]!["character"]);
        Assert.Equal("squarer", (string?)item["textEdit"]!["newText"]);
    }

    [Fact]
    public void CompletesBuiltInNames()
    {
        using var client = Open("(filt");
        var items = client.Request("textDocument/completion", At(0, 5))["result"]!["items"]!.AsArray();
        Assert.Contains(items, i => (string?)i!["label"] == "filter");
    }

    [Fact]
    public void OffersNothingWhereNoNameIsBeingTyped()
    {
        using var client = Open("(define x 1)\n");
        Assert.Empty(client.Request("textDocument/completion", At(1, 0))["result"]!["items"]!.AsArray());
    }
}
