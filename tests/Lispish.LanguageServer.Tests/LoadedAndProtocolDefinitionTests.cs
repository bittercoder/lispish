using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class LoadedAndProtocolDefinitionTests
{
    private const string Module = "(module pr (export Named label))\n(defprotocol Named\n  (label [t] :returns Any))\n";

    private static TestClient Start(TempWorkspace ws, string open)
    {
        var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf(open), File.ReadAllText(Path.Combine(ws.Path, open)));
        return client;
    }

    private static JsonObject At(TempWorkspace ws, string file, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(ws.UriOf(file)),
        ["position"] = TestClient.Position(line, character)
    };

    [Theory]
    [InlineData("(require pr :refer (Named label))\n(label 1)\n", 1, 2)]
    [InlineData("(require pr :as p)\n(p/label 1)\n", 1, 4)]
    [InlineData("(require pr :as p)\n(defrecord R [x])\n(extend R p/Named (label [t] 1))\n", 2, 20)]
    public void Definition_goes_to_a_protocol_function_of_another_file(string user, int line, int character)
    {
        using var ws = new TempWorkspace(("pr.lsp", Module), ("user.lsp", user));
        using var client = Start(ws, "user.lsp");
        var found = client.Request("textDocument/definition", At(ws, "user.lsp", line, character))["result"];
        Assert.NotNull(found);
        Assert.EndsWith("pr.lsp", (string)found["uri"]!);
        Assert.Equal(2, (int)found["range"]!["start"]!["line"]!);
    }

    [Theory]
    [InlineData("(require \"p.lsp\")\n(label 1)\n")]
    [InlineData("(load \"p.lsp\")\n(label 1)\n")]
    public void Definition_goes_to_a_protocol_function_of_a_file_with_no_module(string user)
    {
        using var ws = new TempWorkspace(("p.lsp", "(defprotocol Named\n  (label [t]))\n"), ("user.lsp", user));
        using var client = Start(ws, "user.lsp");
        var found = client.Request("textDocument/definition", At(ws, "user.lsp", 1, 2))["result"];
        Assert.NotNull(found);
        Assert.EndsWith("p.lsp", (string)found["uri"]!);
    }

    [Fact]
    public void Completion_in_a_loaded_file_offers_the_names_of_what_loads_it()
    {
        using var ws = new TempWorkspace(
            ("main.lsp", "(require \"u.lsp\" :refer (helpful))\n(def heights 3)\n(load \"part.lsp\")\n"),
            ("u.lsp", "(module u (export helpful))\n(defn helpful [] 1)\n"),
            ("part.lsp", "(he)\n"));
        using var client = Start(ws, "part.lsp");
        var offered = client.Request("textDocument/completion", At(ws, "part.lsp", 0, 3)).ToJsonString();
        Assert.Contains("\"heights\"", offered);
        Assert.Contains("\"helpful\"", offered);
    }

    [Fact]
    public void Definition_goes_to_a_protocol_function_of_the_loader()
    {
        using var ws = new TempWorkspace(
            ("main.lsp", "(defprotocol Named\n  (label [t]))\n(load \"part.lsp\")\n"), ("part.lsp", "(label 1)\n"));
        using var client = Start(ws, "part.lsp");
        var found = client.Request("textDocument/definition", At(ws, "part.lsp", 0, 2))["result"];
        Assert.NotNull(found);
        Assert.EndsWith("main.lsp", (string)found["uri"]!);
    }

    [Theory]
    [InlineData("part.lsp", 0, 2)]
    [InlineData("main.lsp", 0, 7)]
    public void Rename_and_references_follow_a_loaders_name(string file, int line, int character)
    {
        using var ws = new TempWorkspace(
            ("main.lsp", "(defn area [] 1)\n(load \"part.lsp\")\n"), ("part.lsp", "(area)\n"));
        using var client = Start(ws, file);

        var asked = At(ws, file, line, character);
        asked["context"] = new JsonObject { ["includeDeclaration"] = true };
        var found = client.Request("textDocument/references", asked)["result"]!.AsArray();
        var rename = At(ws, file, line, character);
        rename["newName"] = "size";
        var changes = client.Request("textDocument/rename", rename)["result"]!["changes"]!.AsObject();

        Assert.Equal(2, found.Count);
        Assert.Equal(2, changes.Count);
    }
}
