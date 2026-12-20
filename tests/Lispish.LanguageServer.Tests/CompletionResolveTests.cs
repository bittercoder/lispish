using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class CompletionResolveTests
{
    private const string Uri = "file:///a.lsp";

    private static JsonArray Complete(TestClient client, string text, int line, int character)
    {
        client.Open(Uri, text);
        return client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, character)
        })["result"]!["items"]!.AsArray();
    }

    [Theory]
    [InlineData("(System.Environment.CurrentDirectory.Le")]
    [InlineData("(?System.Environment.CurrentDirectory.Le")]
    [InlineData("(System.Environment.CurrentDirectory?.Le")]
    [InlineData("(let (s \"abc\") (?s.Le")]
    [InlineData("(let (s \"abc\") ($ \"{s?.Le")]
    public void AChainOfMembersIsCompletedByTheTypeBeforeIt(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        var items = Complete(client, text, 0, text.Length);
        var item = Assert.Single(items, i => (string?)i!["label"] == "Length")!;
        // It replaces what follows the last dot, and so leaves the ? and the rest of the name alone.
        Assert.Equal(text.Length - 2, (int)item["textEdit"]!["range"]!["start"]!["character"]!);
        Assert.Equal(text.Length, (int)item["textEdit"]!["range"]!["end"]!["character"]!);
    }

    [Fact]
    public void TheCapabilityIsAdvertised()
    {
        using var client = new TestClient();
        var result = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!;
        Assert.True((bool?)result["capabilities"]!["completionProvider"]!["resolveProvider"]);
    }

    [Fact]
    public void ItemsAreLazyAndCarryWhatIsNeededToResolveThem()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(define (squarer x) x)\n");
        var item = Assert.Single(Complete(client, "(define (squarer x) x)\n(squa", 1, 5), i => (string?)i!["label"] == "squarer")!;
        Assert.Null(item["documentation"]);
        Assert.NotNull(item["data"]);
    }

    [Fact]
    public void AResolvedDefinitionHasItsSignatureAndForm()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(define (squarer x)\n  (* x x))\n");
        var items = Complete(client, "(define (squarer x)\n  (* x x))\n(squa", 2, 5);
        var item = Assert.Single(items, i => (string?)i!["label"] == "squarer")!;
        var resolved = client.Request("completionItem/resolve", item.DeepClone())["result"]!;
        Assert.Equal("squarer", (string?)resolved["label"]);
        Assert.Contains("(define (squarer x)", (string?)resolved["detail"]);
        Assert.Contains("(define (squarer x)", (string?)resolved["documentation"]!["value"]);
        Assert.Equal("markdown", (string?)resolved["documentation"]!["kind"]);
    }

    [Fact]
    public void AResolvedBuiltInSaysWhatItIs()
    {
        using var client = new TestClient();
        client.Initialize();
        var item = Assert.Single(Complete(client, "(filt", 0, 5), i => (string?)i!["label"] == "filter")!;
        var resolved = client.Request("completionItem/resolve", item.DeepClone())["result"]!;
        Assert.Contains("function", (string?)resolved["documentation"]!["value"]);
        Assert.Equal("(filter pred coll)", (string?)resolved["detail"]);
    }

    [Fact]
    public void AnItemWithNothingToSayComesBackAsItWas()
    {
        using var client = new TestClient();
        client.Initialize();
        var item = new JsonObject { ["label"] = "zzz-unknown" };
        var resolved = client.Request("completionItem/resolve", item)["result"]!;
        Assert.Equal("zzz-unknown", (string?)resolved["label"]);
        Assert.Null(resolved["documentation"]);
    }
}
