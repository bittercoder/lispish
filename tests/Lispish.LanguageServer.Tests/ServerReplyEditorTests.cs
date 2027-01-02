using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class ServerReplyEditorTests
{
    private const string Uri = "file:///servers.lsp";

    private const string Code = """
        (defserver counter
          (init [start] start)
          (call :get n :returns Integer (reply n n)))
        (defn-async show []
          (let [c (spawn counter 10)
                got (await (call c :get))]
            (println got)))
        (defn f [(c :type (Pid counter))] :returns nil nil)
        """;

    private static string? Ask(TestClient client, string method, int line, int character) =>
        client.Request(method, new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, character)
        })["result"]?.ToJsonString();

    private static TestClient Open()
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, Code);
        return client;
    }

    [Theory]
    [InlineData(4, 8, "Type: (Pid counter)")]
    [InlineData(5, 9, "Type: Integer")]
    public void Hover_shows_the_server_and_its_reply(int line, int character, string shown)
    {
        using var client = Open();
        Assert.Contains(shown, Ask(client, "textDocument/hover", line, character));
    }

    // The name of the server in a (Pid name) is the server's, so it is found and renamed with it.
    [Fact]
    public void The_server_in_a_pid_type_goes_to_its_definition()
    {
        using var client = Open();
        Assert.Contains("\"line\":0", Ask(client, "textDocument/definition", 7, 25));
    }
}
