using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class ConversionHintTests
{
    private const string Uri = "file:///a.lsp";

    private static List<string?> Arrivals(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return
        [
            .. client.Request("textDocument/inlayHint", new JsonObject
                {
                    ["textDocument"] = TestClient.Uri(Uri),
                    ["range"] = new JsonObject { ["start"] = TestClient.Position(0, 0), ["end"] = TestClient.Position(100, 0) }
                })["result"]!.AsArray()
                .Select(h => (string?)h!["label"]).Where(l => l!.StartsWith('\u2192'))
        ];
    }

    [Theory]
    [InlineData("(defn f [(w :type Double)] w)\n(f 1)", "\u2192 Double")]
    [InlineData("(defn f [(w :type Integer :accepts (:type String :converter (fn [s] (count s))))] w)\n(f \"ab\")", "\u2192 Integer")]
    [InlineData("(defn f [&key (w :type Double)] w)\n(f :w 1)", "\u2192 Double")]
    public void A_converted_value_says_what_it_arrives_as(string text, string expected) => Assert.Equal(expected, Assert.Single(Arrivals(text)));

    [Theory]
    [InlineData("(defn f [(w :type Double)] w)\n(f 1.5)")]
    [InlineData("(defn f [(w :type Double :strict true)] w)\n(f 1)")]
    [InlineData("(sqrt 2)")]
    public void What_is_not_converted_says_nothing(string text) => Assert.Empty(Arrivals(text));
}
