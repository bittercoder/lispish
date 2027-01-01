using System.Text.Json.Nodes;
using Lispish.EditorHelp;

namespace Lispish.LanguageServer.Tests;

public class EditorHelpTests
{
    private const string Uri = "file:///a.lsp";

    [Theory]
    [MemberData(nameof(EditorHelpRows.All), MemberType = typeof(EditorHelpRows))]
    public void The_language_server_offers_them(int index, bool closed)
    {
        var (setup, code, cursor, has, lacks) = EditorHelpRows.Row(index, closed);
        var items = Labels(setup, code, cursor);

        foreach (var item in has) Assert.Contains(item, items);
        foreach (var item in lacks) Assert.DoesNotContain(item, items);
    }

    [Theory]
    [MemberData(nameof(EditorHelpRows.AllOrdered), MemberType = typeof(EditorHelpRows))]
    public void The_language_server_puts_them_first(int index, bool closed)
    {
        var (setup, code, cursor, first) = EditorHelpRows.OrderedRow(index, closed);

        var items = Labels(setup, code, cursor);

        Assert.Equal(first.Order(), items.Take(first.Length).Order());
    }

    [Theory]
    [InlineData("(defrecord Order [(id :type Integer)])\n(defn f [(o :type Order)] (:| o))", ":id")]
    [InlineData("(defn f [(s :type String)] (.| s))", "Length")]
    [InlineData("(System.String:|)", "Join")]
    public void Keys_and_members_say_what_they_are(string code, string label)
    {
        var item = Items(code.Replace("|", ""), code.IndexOf('|')).Single(i => (string)i!["label"]! == label)!;

        Assert.False(string.IsNullOrEmpty((string?)item["detail"]));
    }

    private static List<string> Labels(string setup, string code, int cursor) =>
        [.. Items(setup + code, setup.Length + cursor).Select(i => (string)i!["label"]!)];

    private static JsonArray Items(string text, int offset)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);

        return client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(
                text[..offset].Count(c => c == '\n'), offset - (text[..offset].LastIndexOf('\n') + 1))
        })["result"]!["items"]!.DeepClone().AsArray();
    }
}
