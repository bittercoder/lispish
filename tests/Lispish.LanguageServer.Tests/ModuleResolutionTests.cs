using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>Shared helpers for the tests of how names are followed between files.</summary>
internal static class Ws
{
    public static TestClient Start(TempWorkspace ws, params string[] open)
    {
        var client = new TestClient();
        client.Initialize(ws.RootUri);
        foreach (var file in open) client.Open(ws.UriOf(file), File.ReadAllText(Path.Combine(ws.Path, file)));
        return client;
    }

    public static JsonObject At(TempWorkspace ws, string file, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(ws.UriOf(file)),
        ["position"] = TestClient.Position(line, character)
    };

    public static string Where(JsonNode location) =>
        $"{Path.GetFileName((string)location["uri"]!)}:{(int)location["range"]!["start"]!["line"]!}:{(int)location["range"]!["start"]!["character"]!}";

    public static string[] Refs(TestClient client, TempWorkspace ws, string file, int line, int character)
    {
        var p = At(ws, file, line, character);
        p["context"] = new JsonObject { ["includeDeclaration"] = true };
        return client.Request("textDocument/references", p)["result"]!.AsArray().Select(l => Where(l!)).Order().ToArray();
    }

    /// <summary>Renames and applies the edits, giving the new text of each file that changed, by file name.</summary>
    public static Dictionary<string, string> Rename(TestClient client, TempWorkspace ws, string file, int line, int character, string name)
    {
        var p = At(ws, file, line, character);
        p["newName"] = name;
        var response = client.Request("textDocument/rename", p);
        var result = new Dictionary<string, string>();
        foreach (var (uri, edits) in response["result"]!["changes"]!.AsObject())
        {
            var name2 = Path.GetFileName(new Uri(uri).LocalPath);
            var text = File.ReadAllText(Path.Combine(ws.Path, name2));
            var index = new TextIndex(text);
            foreach (var edit in edits!.AsArray().OrderByDescending(e => (int)e!["range"]!["start"]!["line"]!).ThenByDescending(e => (int)e!["range"]!["start"]!["character"]!))
            {
                var s = index.Offset((int)edit!["range"]!["start"]!["line"]!, (int)edit["range"]!["start"]!["character"]!);
                var e = index.Offset((int)edit["range"]!["end"]!["line"]!, (int)edit["range"]!["end"]!["character"]!);
                text = text[..s] + (string)edit["newText"]! + text[e..];
            }

            result[name2] = text;
        }

        return result;
    }
}

public class NestedRequireTests
{
    private const string Mod = "(module acme.strings (export foo))\n(define (foo s) s)\n";

    [Theory]
    [InlineData("(when true (require acme.strings :refer (foo)))\n(foo 1)\n")]
    [InlineData("(do (if true (require acme.strings :refer (foo)) nil))\n(foo 1)\n")]
    [InlineData("(unless false\n  (require acme.strings :refer (foo)))\n(foo 1)\n")]
    public void ARequireInsideWhenOrDoIsFollowed(string user)
    {
        using var ws = new TempWorkspace(("mod.lsp", Mod), ("user.lsp", user));
        using var client = Ws.Start(ws, "user.lsp");
        var line = user.Split('\n').Length - 2;
        Assert.Equal("mod.lsp:1:9", Ws.Where(client.Request("textDocument/definition", Ws.At(ws, "user.lsp", line, 2))["result"]!));
    }

    [Fact]
    public void ARequireInsideAFunctionBodyIsScopedToIt()
    {
        const string user = "(define (f) (require acme.strings :refer (foo)) (foo 1))\n(foo 2)\n";
        using var ws = new TempWorkspace(("mod.lsp", Mod), ("user.lsp", user));
        using var client = Ws.Start(ws, "user.lsp");
        Assert.Null(client.Request("textDocument/definition", Ws.At(ws, "user.lsp", 1, 2))["result"]);
    }

    [Fact]
    public void RenameReachesANestedRequire()
    {
        const string user = "(when true (require acme.strings :refer (foo)))\n(foo 1)\n";
        using var ws = new TempWorkspace(("mod.lsp", Mod), ("user.lsp", user));
        using var client = Ws.Start(ws, "mod.lsp", "user.lsp");
        var result = Ws.Rename(client, ws, "mod.lsp", 1, 10, "bar");
        Assert.Equal("(when true (require acme.strings :refer (bar)))\n(bar 1)\n", result["user.lsp"]);
    }
}
