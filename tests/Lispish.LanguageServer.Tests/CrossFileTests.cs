using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class CrossFileTests
{
    private const string Module = "(module acme.strings (export shout))\n(defn excite [s] s)\n(defn shout [s] (excite s))\n";
    private const string User = "(require acme.strings :as s :refer (shout))\n(s/shout \"a\")\n(shout \"b\")\n";
    private const string Renamer = "(require \"mod.lsp\" :refer (shout) :rename ((shout yell)))\n(yell 1)\n";

    private static TempWorkspace Files() =>
        new(("mod.lsp", Module), ("user.lsp", User), ("renamer.lsp", Renamer), ("lib/other.lsp", "(defn shout [x] x)"));

    private static TestClient Start(TempWorkspace ws, params string[] open)
    {
        var client = new TestClient();
        client.Initialize(ws.RootUri);
        foreach (var file in open) client.Open(ws.UriOf(file), File.ReadAllText(Path.Combine(ws.Path, file)));
        return client;
    }

    private static JsonObject At(TempWorkspace ws, string file, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(ws.UriOf(file)),
        ["position"] = TestClient.Position(line, character)
    };

    private static string Where(TempWorkspace ws, JsonNode location) =>
        $"{Path.GetFileName((string)location["uri"]!)}:{(int)location["range"]!["start"]!["line"]!}:{(int)location["range"]!["start"]!["character"]!}";

    [Theory]
    [InlineData("user.lsp", 1, 4)] // s/shout
    [InlineData("user.lsp", 2, 2)] // shout, referred
    [InlineData("user.lsp", 0, 38)] // shout in the :refer list
    public void DefinitionGoesToTheModule(string file, int line, int character)
    {
        using var ws = Files();
        using var client = Start(ws, file);
        var response = client.Request("textDocument/definition", At(ws, file, line, character));
        Assert.Equal("mod.lsp:2:6", Where(ws, response["result"]!));
    }

    [Fact]
    public void DefinitionSeesRenamedImports()
    {
        using var ws = Files();
        using var client = Start(ws, "renamer.lsp");
        var response = client.Request("textDocument/definition", At(ws, "renamer.lsp", 1, 2));
        Assert.Equal("mod.lsp:2:6", Where(ws, response["result"]!));
    }

    [Fact]
    public void DefinitionOfAnUnexportedNameIsNotFollowed()
    {
        using var ws = new TempWorkspace(("mod.lsp", Module), ("user.lsp", "(require acme.strings :as s)\n(s/excite 1)\n"));
        using var client = Start(ws, "user.lsp");
        Assert.Null(client.Request("textDocument/definition", At(ws, "user.lsp", 1, 4))["result"]);
    }

    [Fact]
    public void APlainRequireOfAModuleGivesNoBareNameToGoToOrRename()
    {
        using var ws = new TempWorkspace(("mod.lsp", Module), ("user.lsp", "(require acme.strings)\n(shout \"a\")\n"));
        using var client = Start(ws, "user.lsp");
        Assert.Null(client.Request("textDocument/definition", At(ws, "user.lsp", 1, 2))["result"]);

        var rename = At(ws, "mod.lsp", 2, 7);
        rename["newName"] = "yell";
        Assert.DoesNotContain("user.lsp", client.Request("textDocument/rename", rename).ToJsonString());
    }

    private const string Protocols = "(module pr (export Named label))\n(defprotocol Named (label [t] :returns Any))\n";

    [Fact]
    public void AMethodOfExtendCanBeRenamedWithoutBeingInScope()
    {
        const string user = "(require \"pr.lsp\")\n(defrecord R [x])\n(extend R pr/Named (label [t] 1))\n";
        using var ws = new TempWorkspace(("pr.lsp", Protocols), ("user.lsp", user));
        using var client = Start(ws, "user.lsp");

        var rename = At(ws, "user.lsp", 2, 20);
        rename["newName"] = "title";
        var changes = client.Request("textDocument/rename", rename)["result"]!["changes"]!;

        Assert.Single(changes[ws.UriOf("user.lsp")]!.AsArray());
        Assert.NotNull(changes[ws.UriOf("pr.lsp")]);
    }

    [Fact]
    public void RenamingAProtocolMethodLeavesTheExtendOfAnotherProtocol()
    {
        const string user = "(require \"pr.lsp\" :as p)\n(defprotocol Other (label [t] :returns Any))\n"
            + "(defrecord R [x])\n(extend R Other (label [t] 1))\n";
        using var ws = new TempWorkspace(("pr.lsp", Protocols), ("user.lsp", user));
        using var client = Start(ws, "pr.lsp", "user.lsp");

        var rename = At(ws, "pr.lsp", 1, 20);
        rename["newName"] = "title";

        Assert.DoesNotContain("user.lsp", client.Request("textDocument/rename", rename).ToJsonString());
    }

    [Fact]
    public void ABuiltInModuleIsNotTakenFromAFile()
    {
        using var ws = new TempWorkspace(("lispish/frames.lsp", "(defn columns [x] x)\n"),
            ("user.lsp", "(require lispish.frames :as f)\n(f/columns 1)\n"));
        using var client = Start(ws, "user.lsp");
        Assert.Null(client.Request("textDocument/definition", At(ws, "user.lsp", 1, 4))["result"]);
    }

    [Fact]
    public void DefinitionUsesOpenTextOfTheModule()
    {
        using var ws = Files();
        using var client = Start(ws, "user.lsp");
        client.Open(ws.UriOf("mod.lsp"), "\n\n\n(module acme.strings (export shout))\n(defn shout [s] s)\n");
        var response = client.Request("textDocument/definition", At(ws, "user.lsp", 2, 2));
        Assert.Equal("mod.lsp:4:6", Where(ws, response["result"]!));
    }

    [Fact]
    public void ReferencesSpanTheModuleAndItsImporters()
    {
        using var ws = Files();
        using var client = Start(ws, "user.lsp");
        var p = At(ws, "user.lsp", 2, 2);
        p["context"] = new JsonObject { ["includeDeclaration"] = true };
        var found = client.Request("textDocument/references", p)["result"]!.AsArray().Select(l => Where(ws, l!)).Order().ToArray();
        Assert.Equal(new[] { "mod.lsp:0:29", "mod.lsp:2:6", "renamer.lsp:0:27", "renamer.lsp:0:44", "renamer.lsp:0:50", "renamer.lsp:1:1",
            "user.lsp:0:36", "user.lsp:1:3", "user.lsp:2:1" }.Order(), found);
    }

    [Fact]
    public void ReferencesFromTheModuleReachImporters()
    {
        using var ws = Files();
        using var client = Start(ws, "mod.lsp");
        var p = At(ws, "mod.lsp", 2, 7);
        p["context"] = new JsonObject { ["includeDeclaration"] = false };
        var found = client.Request("textDocument/references", p)["result"]!.AsArray().Select(l => Where(ws, l!)).ToArray();
        Assert.Contains("user.lsp:1:3", found);
        Assert.DoesNotContain("mod.lsp:2:6", found);
        Assert.DoesNotContain(found, f => f.StartsWith("other.lsp"));
    }

    // Applies the multi-file edit to the files' texts.
    private static Dictionary<string, string> Applied(TempWorkspace ws, JsonNode response)
    {
        Assert.Null(response["error"]);
        var result = new Dictionary<string, string>();
        foreach (var (uri, edits) in response["result"]!["changes"]!.AsObject())
        {
            var file = Path.GetFileName(uri);
            var lines = File.ReadAllText(Path.Combine(ws.Path, file)).Split('\n');
            var text = string.Join('\n', lines);
            var starts = new int[lines.Length];
            for (var i = 1; i < lines.Length; i++) starts[i] = starts[i - 1] + lines[i - 1].Length + 1;
            int Offset(JsonNode p) => starts[(int)p["line"]!] + (int)p["character"]!;
            foreach (var e in edits!.AsArray().OrderByDescending(e => Offset(e!["range"]!["start"]!)))
                text = text[..Offset(e!["range"]!["start"]!)] + (string)e["newText"]! + text[Offset(e["range"]!["end"]!)..];
            result[file] = text;
        }

        return result;
    }

    private static JsonNode Rename(TestClient client, JsonObject at, string name)
    {
        at["newName"] = name;
        return client.Request("textDocument/rename", at);
    }

    [Fact]
    public void RenameUpdatesDefinitionExportsAndEveryImporter()
    {
        using var ws = Files();
        using var client = Start(ws, "mod.lsp");
        var result = Applied(ws, Rename(client, At(ws, "mod.lsp", 2, 7), "yell-loud"));
        Assert.Equal("(module acme.strings (export yell-loud))\n(defn excite [s] s)\n(defn yell-loud [s] (excite s))\n", result["mod.lsp"]);
        Assert.Equal("(require acme.strings :as s :refer (yell-loud))\n(s/yell-loud \"a\")\n(yell-loud \"b\")\n", result["user.lsp"]);
        Assert.Equal("(require \"mod.lsp\" :refer (yell-loud) :rename ((yell-loud yell)))\n(yell 1)\n", result["renamer.lsp"]);
        Assert.False(result.ContainsKey("other.lsp"));
    }

    [Fact]
    public void RenameFromAnImporterAtAQualifiedName()
    {
        using var ws = Files();
        using var client = Start(ws, "user.lsp");
        var prepared = client.Request("textDocument/prepareRename", At(ws, "user.lsp", 1, 5));
        Assert.Equal("shout", (string)prepared["result"]!["placeholder"]!);
        Assert.Equal(3, (int)prepared["result"]!["range"]!["start"]!["character"]!);
        var result = Applied(ws, Rename(client, At(ws, "user.lsp", 1, 5), "bellow"));
        Assert.Contains("(export bellow)", result["mod.lsp"]);
        Assert.Contains("(s/bellow \"a\")", result["user.lsp"]);
    }

    [Fact]
    public void RenameUsesTheTextOfOpenImporters()
    {
        using var ws = Files();
        using var client = Start(ws, "mod.lsp");
        client.Open(ws.UriOf("user.lsp"), "\n(require acme.strings :refer (shout))\n(shout 1)\n");
        var response = Rename(client, At(ws, "mod.lsp", 2, 7), "bellow");
        var changes = response["result"]!["changes"]!.AsObject();
        var edits = changes[ws.UriOf("user.lsp")]!.AsArray();
        Assert.Equal([1, 2], edits.Select(e => (int)e!["range"]!["start"]!["line"]!).Order());
    }

    [Fact]
    public void RenameRefusesAClashInAnImporter()
    {
        using var ws = new TempWorkspace(("mod.lsp", Module),
            ("user.lsp", "(require acme.strings :refer (shout))\n(defn bellow [] 1)\n(shout 1)\n"));
        using var client = Start(ws, "mod.lsp");
        var response = Rename(client, At(ws, "mod.lsp", 2, 7), "bellow");
        Assert.NotNull(response["error"]);
    }

    [Fact]
    public void RenameStillRefusesBuiltIns()
    {
        using var ws = new TempWorkspace(("user.lsp", "(require acme.strings :as s)\n(+ 1 2)\n(s/nothing 1)\n"));
        using var client = Start(ws, "user.lsp");
        Assert.NotNull(client.Request("textDocument/prepareRename", At(ws, "user.lsp", 1, 2))["error"]);
        Assert.NotNull(client.Request("textDocument/prepareRename", At(ws, "user.lsp", 2, 6))["error"]);
    }

    [Fact]
    public void UnparsableFilesAreSkipped()
    {
        using var ws = new TempWorkspace(("mod.lsp", Module), ("user.lsp", User), ("broken.lsp", "(require acme.strings :refer (shout)\n(shout"));
        using var client = Start(ws, "mod.lsp");
        var result = Applied(ws, Rename(client, At(ws, "mod.lsp", 2, 7), "bellow"));
        Assert.True(result.ContainsKey("user.lsp"));
        Assert.False(result.ContainsKey("broken.lsp"));
    }
}

public class CrossFileHoverAndCompletionTests
{
    private const string Module = "(module acme.strings (export shout yell))\n(defn excite [s] s)\n(defn shout [s] (excite s))\n(defn yell [s] s)\n";

    private static (TempWorkspace Ws, TestClient Client) Start(string user)
    {
        var ws = new TempWorkspace(("mod.lsp", Module), ("user.lsp", user));
        var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("user.lsp"), user);
        return (ws, client);
    }

    private static JsonObject At(TempWorkspace ws, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(ws.UriOf("user.lsp")),
        ["position"] = TestClient.Position(line, character)
    };

    private static string[] Labels(TestClient client, JsonObject at) =>
        [.. client.Request("textDocument/completion", at)["result"]!["items"]!.AsArray().Select(i => (string)i!["label"]!)];

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 2)]
    public void HoverShowsTheImportedDefinition(int line, int character)
    {
        var (ws, client) = Start("(require acme.strings :as s :refer (shout))\n(s/shout 1)\n(shout 2)\n");
        using (ws) using (client)
        {
            var text = (string?)client.Request("textDocument/hover", At(ws, line, character))["result"]?["contents"]?["value"];
            Assert.Contains("(defn shout [s]", text);
            Assert.Contains("acme.strings", text);
        }
    }

    [Fact]
    public void CompletionAfterAnAliasOffersTheModulesExports()
    {
        var (ws, client) = Start("(require acme.strings :as s)\n(s/)\n");
        using (ws) using (client)
        {
            var labels = Labels(client, At(ws, 1, 3));
            Assert.Contains("s/shout", labels);
            Assert.Contains("s/yell", labels);
            Assert.DoesNotContain("s/excite", labels);
        }
    }

    [Fact]
    public void CompletionFiltersByWhatIsTypedAfterTheAlias()
    {
        var (ws, client) = Start("(require acme.strings :as s)\n(s/sh)\n");
        using (ws) using (client)
        {
            var labels = Labels(client, At(ws, 1, 5));
            Assert.Contains("s/shout", labels);
            Assert.DoesNotContain("s/yell", labels);
        }
    }

    [Fact]
    public void CompletionOffersReferredNamesUnderTheirLocalNames()
    {
        var (ws, client) = Start("(require acme.strings :refer (shout yell) :rename ((yell cry)))\n(cr)\n(sh)\n");
        using (ws) using (client)
        {
            Assert.Contains("cry", Labels(client, At(ws, 1, 3)));
            Assert.Contains("shout", Labels(client, At(ws, 2, 3)));
        }
    }
}

public class BareRequireTests
{
    private const string Required = "(defn shout [s] s)\n";
    private const string User = "(require \"mod.lsp\")\n(shout 1)\n";

    private static (TempWorkspace Ws, TestClient Client) Start()
    {
        var ws = new TempWorkspace(("mod.lsp", Required), ("user.lsp", User));
        var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("user.lsp"), User);
        return (ws, client);
    }

    private static JsonObject At(TempWorkspace ws) => new()
    {
        ["textDocument"] = TestClient.Uri(ws.UriOf("user.lsp")),
        ["position"] = TestClient.Position(1, 2)
    };

    [Fact]
    public void ReferencesFollowAnUnqualifiedImport()
    {
        var (ws, client) = Start();
        using (ws) using (client)
        {
            var p = At(ws);
            p["context"] = new JsonObject { ["includeDeclaration"] = true };
            var found = client.Request("textDocument/references", p)["result"]!.AsArray().Select(l => Path.GetFileName((string)l!["uri"]!)).ToArray();
            Assert.Contains("mod.lsp", found);
            Assert.Contains("user.lsp", found);
        }
    }

    [Fact]
    public void RenameEditsTheImporter()
    {
        var (ws, client) = Start();
        using (ws) using (client)
        {
            var p = At(ws);
            p["newName"] = "bellow";
            var changes = client.Request("textDocument/rename", p)["result"]!["changes"]!.AsObject();
            Assert.Contains(changes, c => c.Key.EndsWith("user.lsp"));
            Assert.Contains(changes, c => c.Key.EndsWith("mod.lsp"));
        }
    }

    [Fact]
    public void HoverAndDefinitionFollowAnUnqualifiedImport()
    {
        var (ws, client) = Start();
        using (ws) using (client)
        {
            Assert.Contains("(defn shout [s]", (string?)client.Request("textDocument/hover", At(ws))["result"]?["contents"]?["value"]);
            var def = client.Request("textDocument/definition", At(ws))["result"]!;
            Assert.EndsWith("mod.lsp", (string)def["uri"]!);
        }
    }
}

public class RenamedImportTests
{
    private const string Module = "(module acme.strings (export foo))\n(defn foo [s] s)\n";
    private const string User = "(require acme.strings :refer (foo) :rename ((foo barbaz)))\n(foo 1)\n(barbaz 2)\n";

    private static JsonObject At(TempWorkspace ws, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(ws.UriOf("user.lsp")),
        ["position"] = TestClient.Position(line, character)
    };

    private static (TempWorkspace, TestClient) Start()
    {
        var ws = new TempWorkspace(("mod.lsp", Module), ("user.lsp", User));
        var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("user.lsp"), User);
        return (ws, client);
    }

    [Fact]
    public void ABareOriginalNameOutsideTheRequireDoesNotResolveToTheOrigin()
    {
        var (ws, client) = Start();
        using (ws) using (client)
        {
            Assert.Null(client.Request("textDocument/definition", At(ws, 1, 2))["result"]);
            Assert.NotNull(client.Request("textDocument/definition", At(ws, 2, 2))["result"]);
            Assert.NotNull(client.Request("textDocument/definition", At(ws, 0, 46))["result"]); // foo in the :rename list
        }
    }

    [Fact]
    public void PrepareRenameOfAnUnqualifiedRenamedImportCoversTheLocalName()
    {
        var (ws, client) = Start();
        using (ws) using (client)
        {
            var r = client.Request("textDocument/prepareRename", At(ws, 2, 2))["result"]!;
            Assert.Equal("barbaz", (string)r["placeholder"]!);
            Assert.Equal(1, (int)r["range"]!["start"]!["character"]!);
            Assert.Equal(7, (int)r["range"]!["end"]!["character"]!);
        }
    }
}
