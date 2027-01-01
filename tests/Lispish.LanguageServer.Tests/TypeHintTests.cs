using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class TypeHintTests
{
    private const string Uri = "file:///hints.lsp";

    private const string Code = """
        (defrecord Order [(total :type Decimal)])
        (defn demo [(all :type (List Order))]
          (let [totals (map :total all)
                top (first (filter (fn [o] (> (:total o) 1M)) all))
                n 1]
            (println totals top n)))
        """;

    private static TestClient Open(string code)
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, code);
        return client;
    }

    [Fact]
    public void Inlay_hints_show_the_types_that_were_worked_out()
    {
        using var client = Open(Code);
            var hints = client.Request("textDocument/inlayHint", new JsonObject
            {
                ["textDocument"] = TestClient.Uri(Uri),
                ["range"] = new JsonObject { ["start"] = TestClient.Position(0, 0), ["end"] = TestClient.Position(9, 0) }
            })["result"]!.AsArray();
            var types = hints.Where(h => (int?)h!["kind"] == 1).Select(h => (string?)h!["label"]).Order(StringComparer.Ordinal).ToList();
            Assert.Equal([": (LazySeq Decimal)", ": (or Order nil)", ": Order"], types);
    }

    [Fact]
    public void Hover_shows_the_type_of_a_name()
    {
        using var client = Open(Code);
            var hover = client.Request("textDocument/hover", new JsonObject
            {
                ["textDocument"] = TestClient.Uri(Uri),
                ["position"] = TestClient.Position(5, 15)
            })["result"]!;
            Assert.Contains("Type: (LazySeq Decimal)", (string?)hover["contents"]!["value"]);
    }

    [Fact]
    public void A_name_with_type_variables_is_the_name_without_them()
    {
        using var client = Open("(defn pick<A> [(x :type A)] x)\n(pick 1)\n");
            var definition = client.Request("textDocument/definition", new JsonObject
            {
                ["textDocument"] = TestClient.Uri(Uri),
                ["position"] = TestClient.Position(1, 2)
            })["result"]!;
            Assert.Equal(0, (int?)definition["range"]!["start"]!["line"]);
            Assert.Equal(10, (int?)definition["range"]!["end"]!["character"]);
    }
}
