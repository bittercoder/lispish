using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class WorkspaceTests
{
    private static string[] Names(JsonNode response) =>
        [.. response["result"]!.AsArray().Select(s => (string)s!["name"]!)];

    private static JsonNode Query(TestClient client, string query) =>
        client.Request("workspace/symbol", new JsonObject { ["query"] = query });

    [Fact]
    public void AdvertisesWorkspaceSymbols()
    {
        using var client = new TestClient();
        var result = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() });
        Assert.True((bool)result["result"]!["capabilities"]!["workspaceSymbolProvider"]!);
    }

    [Fact]
    public void FindsDefinitionsInFilesOnDisk()
    {
        using var ws = new TempWorkspace(("a.lsp", "(define (alpha) 1)"), ("sub/b.lsp", "(define beta 2)\n(defrecord Point (x y))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        var response = Query(client, "");
        Assert.Equal(["Point", "alpha", "beta"], Names(response).Order(StringComparer.Ordinal));
        var beta = response["result"]!.AsArray().First(s => (string)s!["name"]! == "beta")!;
        Assert.Equal(ws.UriOf("sub/b.lsp"), (string)beta["location"]!["uri"]!);
        Assert.Equal(0, (int)beta["location"]!["range"]!["start"]!["line"]!);
        Assert.Equal(8, (int)beta["location"]!["range"]!["start"]!["character"]!);
    }

    [Fact]
    public void FiltersBySubsequenceIgnoringCase()
    {
        using var ws = new TempWorkspace(("a.lsp", "(define (make-widget) 1)\n(define (wombat) 2)\n(define other 3)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        Assert.Equal(["make-widget"], Names(Query(client, "MKWDG")));
        Assert.Equal(["wombat"], Names(Query(client, "wmb")));
        Assert.Empty(Names(Query(client, "zzz")));
    }

    [Fact]
    public void SkipsBuildFoldersAndOtherFiles()
    {
        using var ws = new TempWorkspace(("bin/x.lsp", "(define hidden1 1)"), ("obj/x.lsp", "(define hidden2 1)"),
            ("node_modules/x.lsp", "(define hidden3 1)"), (".git/x.lsp", "(define hidden4 1)"),
            ("notes.txt", "(define hidden5 1)"), ("ok.lsp", "(define shown 1)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        Assert.Equal(["shown"], Names(Query(client, "")));
    }

    [Fact]
    public void SkipsFilesThatDoNotParse()
    {
        using var ws = new TempWorkspace(("bad.lsp", "(define (oops"), ("ok.lsp", "(define fine 1)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        Assert.Equal(["fine"], Names(Query(client, "")));
    }

    [Fact]
    public void ScansEveryWorkspaceFolder()
    {
        using var one = new TempWorkspace(("a.lsp", "(define one 1)"));
        using var two = new TempWorkspace(("b.lsp", "(define two 2)"));
        using var client = new TestClient();
        client.Initialize(null, [one.RootUri, two.RootUri]);
        Assert.Equal(["one", "two"], Names(Query(client, "")).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void OpenTextWinsOverDisk()
    {
        using var ws = new TempWorkspace(("a.lsp", "(define ondisk 1)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("a.lsp"), "(define inbuffer 1)");
        Assert.Equal(["inbuffer"], Names(Query(client, "")));
        client.Notify("textDocument/didClose", new JsonObject { ["textDocument"] = TestClient.Uri(ws.UriOf("a.lsp")) });
        client.Request("workspace/symbol", new JsonObject { ["query"] = "" });
        Assert.Equal(["ondisk"], Names(Query(client, "")));
    }

    [Fact]
    public void IncludesOpenDocumentsOutsideTheWorkspace()
    {
        using var client = new TestClient();
        client.Initialize(null);
        client.Open("file:///elsewhere/x.lsp", "(define loose 1)");
        Assert.Equal(["loose"], Names(Query(client, "")));
    }

    [Fact]
    public void RegistersForFileWatchingWhenTheClientCan()
    {
        using var ws = new TempWorkspace();
        using var client = new TestClient();
        client.Initialize(ws.RootUri, watching: true);
        client.Request("workspace/symbol", new JsonObject { ["query"] = "" });
        var registration = client.Notification("client/registerCapability");
        Assert.Equal("workspace/didChangeWatchedFiles",
            (string)registration["registrations"]![0]!["method"]!);
    }

    [Fact]
    public void FollowsFilesCreatedChangedAndDeleted()
    {
        using var ws = new TempWorkspace(("a.lsp", "(define first 1)"), ("gone.lsp", "(define doomed 1)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        ws.Write("a.lsp", "(define second 1)");
        ws.Write("new.lsp", "(define fresh 1)");
        ws.Delete("gone.lsp");
        client.Notify("workspace/didChangeWatchedFiles", new JsonObject
        {
            ["changes"] = new JsonArray(
                new JsonObject { ["uri"] = ws.UriOf("a.lsp"), ["type"] = 2 },
                new JsonObject { ["uri"] = ws.UriOf("new.lsp"), ["type"] = 1 },
                new JsonObject { ["uri"] = ws.UriOf("gone.lsp"), ["type"] = 3 })
        });
        Assert.Equal(["fresh", "second"], Names(Query(client, "")).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FollowsWorkspaceFolderChanges()
    {
        using var one = new TempWorkspace(("a.lsp", "(define one 1)"));
        using var two = new TempWorkspace(("b.lsp", "(define two 2)"));
        using var client = new TestClient();
        client.Initialize(null, [one.RootUri]);
        client.Notify("workspace/didChangeWorkspaceFolders", new JsonObject
        {
            ["event"] = new JsonObject
            {
                ["added"] = new JsonArray(new JsonObject { ["uri"] = two.RootUri, ["name"] = "two" }),
                ["removed"] = new JsonArray(new JsonObject { ["uri"] = one.RootUri, ["name"] = "one" })
            }
        });
        Assert.Equal(["two"], Names(Query(client, "")));
    }
}
