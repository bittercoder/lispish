using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

// module/Type, which a require gives whether or not it names anything else.
public class ModuleNameTypeTests
{
    private const string Module = "(module acme.geo (export Point))\n(defrecord Point [x])\n";
    private const string User = "(require acme.geo)\n(defn f [(p :type acme.geo/Point)] :returns Any p)\n";

    private static (TempWorkspace Ws, TestClient Client) Start()
    {
        var ws = new TempWorkspace(("geo.lsp", Module), ("acme/geo.lsp", Module), ("user.lsp", User));
        File.Delete(Path.Combine(ws.Path, "geo.lsp"));
        var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("user.lsp"), User);
        return (ws, client);
    }

    private static JsonObject At(TempWorkspace ws, int line, int character) => new()
    {
        ["textDocument"] = TestClient.Uri(ws.UriOf("user.lsp")),
        ["position"] = TestClient.Position(line, character)
    };

    [Fact]
    public void Definition_goes_to_the_type()
    {
        var (ws, client) = Start();
        using var _ = ws;
        using var __ = client;

        var response = client.Request("textDocument/definition", At(ws, 1, 28));

        Assert.EndsWith("acme/geo.lsp", (string)response["result"]!["uri"]!);
        Assert.Equal(1, (int)response["result"]!["range"]!["start"]!["line"]!);
    }

    [Fact]
    public void Rename_keeps_the_modules_name_before_the_new_one()
    {
        var (ws, client) = Start();
        using var _ = ws;
        using var __ = client;
        var parameters = At(ws, 1, 28);
        parameters["newName"] = "Spot";

        var changes = client.Request("textDocument/rename", parameters)["result"]!["changes"]!.AsObject();

        var edit = Assert.Single(changes[ws.UriOf("user.lsp")]!.AsArray())!;
        Assert.Equal((1, 27, 32), ((int)edit["range"]!["start"]!["line"]!,
            (int)edit["range"]!["start"]!["character"]!, (int)edit["range"]!["end"]!["character"]!));
        Assert.Equal("Spot", (string)edit["newText"]!);
        Assert.NotEmpty(changes[ws.UriOf("acme/geo.lsp")]!.AsArray());
    }

    [Theory]
    [InlineData("(def origin 0)", "origin")]
    [InlineData("(defn origin [] 0)", "origin")]
    public void A_value_written_with_the_modules_name_is_not_followed(string definition, string name)
    {
        var user = $"(require acme.geo)\nacme.geo/{name}\n";
        using var ws = new TempWorkspace(("acme/geo.lsp", $"(module acme.geo (export {name}))\n{definition}\n"), ("user.lsp", user));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("user.lsp"), user);

        Assert.Null(client.Request("textDocument/definition", At(ws, 1, 10))["result"]);
    }
}
