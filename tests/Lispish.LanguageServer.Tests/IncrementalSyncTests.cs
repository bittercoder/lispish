using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class IncrementalSyncTests
{
    private const string Uri = "file:///a.lsp";

    private static JsonObject Edit(int startLine, int startCharacter, int endLine, int endCharacter, string text) => new()
    {
        ["range"] = new JsonObject
        {
            ["start"] = TestClient.Position(startLine, startCharacter),
            ["end"] = TestClient.Position(endLine, endCharacter)
        },
        ["text"] = text
    };

    private static void Change(TestClient client, params JsonObject[] changes) => client.Notify("textDocument/didChange", new JsonObject
    {
        ["textDocument"] = new JsonObject { ["uri"] = Uri, ["version"] = 2 },
        ["contentChanges"] = new JsonArray([.. changes.Select(c => (JsonNode)c)])
    });

    private static string[] Names(TestClient client) => [.. client.Request("textDocument/documentSymbol",
        new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!.AsArray().Select(s => (string)s!["name"]!)];

    private static TestClient Open(string text)
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client;
    }

    [Fact]
    public void IncrementalSyncIsAdvertised()
    {
        using var client = new TestClient();
        var result = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!;
        Assert.Equal(2, (int?)result["capabilities"]!["textDocumentSync"]!["change"]);
    }

    [Fact]
    public void ARangeReplacesJustThatText()
    {
        using var client = Open("(def alpha 1)\n(def beta 2)");
        Change(client, Edit(1, 5, 1, 9, "gamma"));
        Assert.Equal(["alpha", "gamma"], Names(client));
    }

    [Fact]
    public void ChangesInOneNotificationApplyInOrderEachToTheResultOfThePrevious()
    {
        using var client = Open("(def alpha 1)");
        // The second change's position is in the text after the first has been made.
        Change(client, Edit(0, 5, 0, 10, "a-much-longer-name"), Edit(0, 24, 0, 25, "2"), Edit(1, 0, 1, 0, "\n(def z 1)"));
        Assert.Equal(["a-much-longer-name", "z"], Names(client));
    }

    [Fact]
    public void ACharacterIsAUtf16CodeUnit()
    {
        // The emoji is two code units, so "beta" begins at character 22 on its line.
        using var client = Open("(def alpha \"\U0001F600\") (def beta 1)");
        Change(client, Edit(0, 22, 0, 26, "gamma"));
        Assert.Equal(["alpha", "gamma"], Names(client));
    }

    [Fact]
    public void InsertionAtTheEndAndDeletionAcrossLinesWork()
    {
        using var client = Open("(def a 1)\n(def b 2)\n(def c 3)");
        Change(client, Edit(0, 9, 2, 0, "\n"));
        Assert.Equal(["a", "c"], Names(client));
        Change(client, Edit(1, 9, 1, 9, "\n(def d 4)"));
        Assert.Equal(["a", "c", "d"], Names(client));
    }

    [Fact]
    public void ACarriageReturnBeforeANewlineIsNotACharacter()
    {
        using var client = Open("(def a 1)\r\n(def b 2)");
        Change(client, Edit(1, 5, 1, 6, "c"));
        Assert.Equal(["a", "c"], Names(client));
        // Past the end of a line is the end of the line, before the \r.
        Change(client, Edit(0, 99, 0, 99, " ; end"));
        Assert.Equal(["a", "c"], Names(client));
    }

    [Fact]
    public void ANotificationWithoutARangeStillReplacesTheWholeText()
    {
        using var client = Open("(def old 1)");
        Change(client, new JsonObject { ["text"] = "(def new 1)" });
        Assert.Equal(["new"], Names(client));
    }

    [Fact]
    public void DiagnosticsFollowTheEditedText()
    {
        using var client = Open("(def a 1)");
        client.Notification("textDocument/publishDiagnostics");
        Change(client, Edit(0, 9, 0, 9, ")"));
        var published = client.Notification("textDocument/publishDiagnostics");
        Assert.NotEmpty(published["diagnostics"]!.AsArray());
    }
}
