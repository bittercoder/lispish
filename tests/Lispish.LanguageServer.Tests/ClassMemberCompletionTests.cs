using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class ClassMemberCompletionTests
{
    private const string Uri = "file:///a.lsp";

    private static List<string> Labels(string source)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, source);
        var lines = source.Split('\n');
        return [.. client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(lines.Length - 1, lines[^1].Length)
        })["result"]!["items"]!.AsArray().Select(i => (string)i!["label"]!)];
    }

    private const string Counter =
        "(defclass Counter (property Count int get set) (static Make ((n int)) Counter (new Counter n)) (static Zero () Counter (new Counter 0)) (method Bump (this) void 1))\n";

    [Fact]
    public void AClassOfTheTextOffersItsStaticMembers()
    {
        Assert.Equal(["Make"], Labels(Counter + "(Counter:Ma"));
        Assert.Equal(["Make", "Zero"], Labels(Counter + "(Counter:").Where(l => l is "Make" or "Zero").Order());
    }

    [Fact]
    public void AnInstanceMemberIsNotOfferedAsAStaticOne() => Assert.DoesNotContain("Bump", Labels(Counter + "(Counter:"));

    [Fact]
    public void AClassWithABaseClassOffersWhatItWrites() =>
        Assert.Contains("Own", Labels("(defclass Base (static Make () Base (new Base)))\n(defclass Derived (:extends Base (static Own () Derived (new Derived))))\n(Derived:Ow"));

    [Fact]
    public void AClassOfAnotherFileOfTheWorkspaceOffersItsStaticMembers()
    {
        using var ws = new TempWorkspace(
            ("shapes.lsp", "(module shapes (export Square))\n(defclass Square (static Unit () Square (new Square)) (static Of ((n int)) Square (new Square)))\n"),
            ("user.lsp", "(require \"shapes.lsp\" :refer (Square))\n(Square:Unit)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("shapes.lsp"), File.ReadAllText(Path.Combine(ws.Path, "shapes.lsp")));
        client.Open(ws.UriOf("user.lsp"), File.ReadAllText(Path.Combine(ws.Path, "user.lsp")));
        // Typing makes the text unparseable, so what it requires is from when it last was.
        client.Notify("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = ws.UriOf("user.lsp"), ["version"] = 2 },
            ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = "(require \"shapes.lsp\" :refer (Square))\n(Square:U" })
        });
        var items = client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(ws.UriOf("user.lsp")),
            ["position"] = TestClient.Position(1, 9)
        })["result"]!["items"]!.AsArray();
        Assert.Equal(["Unit"], items.Select(i => (string)i!["label"]!));
    }
}
