using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class TypeNavigationTests
{
    private const string Uri = "file:///a.lsp";

    private const string Enum = "(defenum Colour :red (:green \"go\"))\n";

    private static (TestClient Client, string Text, JsonObject Position) Opened(string textWithCursor)
    {
        var offset = textWithCursor.IndexOf('|');
        var text = textWithCursor.Remove(offset, 1);
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return (client, text, new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(
                text[..offset].Count(c => c == '\n'), offset - (text[..offset].LastIndexOf('\n') + 1))
        });
    }

    private static JsonNode? Request(string method, string textWithCursor, string? newName = null)
    {
        var (client, _, position) = Opened(textWithCursor);
        using var owned = client;
        if (newName is not null) position["newName"] = newName;
        return client.Request(method, position)["result"];
    }

    private static string Hover(string source) => (string)Request("textDocument/hover", source)!["contents"]!["value"]!;

    [Theory]
    [InlineData("(defn f [(x :type Int|eger)] x)", "A whole number of any size.")]
    [InlineData("(defn f [(x :type Int|eger", "A whole number of any size.")]
    [InlineData("(defn f [(x :type (o|r String nil))] x)", "A value of any one of the types.")]
    [InlineData("(defn f [(x :type (o|r String", "A value of any one of the types.")]
    [InlineData("(supervisor :one-for-a|ll (list))", "ends the others too and restarts all")]
    [InlineData("(supervisor :one-for-a|ll", "ends the others too and restarts all")]
    public void Hover_is_about_the_type_or_the_value(string source, string said) => Assert.Contains(said, Hover(source));

    [Theory]
    [InlineData(Enum + "(defn paint [(c :type Col|our)] c)")]
    [InlineData(Enum + "(defn paint [(c :type Col|our")]
    [InlineData("(defrecord Colour [n])\n(defn paint [(c :type Col|our)] c)")]
    [InlineData("(defrecord Colour [n])\n(defn paint [(c :type (or Col|our nil")]
    public void A_type_goes_to_its_definition(string source)
    {
        var found = Request("textDocument/definition", source)!;
        var range = (found is JsonArray array ? array[0]! : found)["range"]!;

        Assert.Equal(0, (int)range["start"]!["line"]!);
    }

    [Theory]
    [InlineData(Enum + "(defn paint [(c :type Col|our)] c)\n(def (d :type Colour) :red)")]
    [InlineData("(defrecord Colour [n])\n(def (d :type Colour) nil)\n(defn paint [(c :type (or Col|our nil))] c)")]
    // Rename needs a document that parses, so there is no open case.
    public void A_type_is_renamed_where_it_is_written(string source) =>
        Assert.Equal(3, Request("textDocument/rename", source, "Hue")!["changes"]![Uri]!.AsArray().Count);

    // A program's own type may have the name of a type that takes an item type.
    [Theory]
    [InlineData("Task")]
    [InlineData("Atom")]
    [InlineData("TRef")]
    public void A_type_of_the_programs_own_named_as_a_holder_is_renamed(string name)
    {
        var at = name[..2] + "|" + name[2..];
        var source = $"(defrecord {name} [n])\n(def (d :type {name}) nil)\n(defn paint [(c :type (or {at} nil))] c)";

        Assert.Equal(3, Request("textDocument/rename", source, "Hue")!["changes"]![Uri]!.AsArray().Count);
        var found = Request("textDocument/definition", source)!;
        Assert.Equal(0, (int)(found is JsonArray array ? array[0]! : found)["range"]!["start"]!["line"]!);
    }

    // Each token as its text and kind.
    private static List<(string Text, string Kind)> Tokens(string text)
    {
        using var client = new TestClient();
        var legend = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!
            ["capabilities"]!["semanticTokensProvider"]!["legend"]!["tokenTypes"]!.AsArray();
        client.Open(Uri, text);
        var data = client.Request("textDocument/semanticTokens/full", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })
            ["result"]!["data"]!.AsArray().Select(n => (int)n!).ToArray();
        var lines = text.Split('\n');
        var found = new List<(string, string)>();
        var (line, character) = (0, 0);
        for (var i = 0; i < data.Length; i += 5)
        {
            (line, character) = (line + data[i], data[i] == 0 ? character + data[i + 1] : data[i + 1]);
            found.Add((lines[line].Substring(character, data[i + 2]), (string)legend[data[i + 3]]!));
        }

        return found;
    }

    [Theory]
    [InlineData(Enum + "(defn paint [(c :type Colour) (n :type String)] c)")]
    [InlineData(Enum + "(defn paint [(c :type Colour) (n :type String")]
    public void Types_are_coloured_as_types(string source)
    {
        var tokens = Tokens(source);

        Assert.Contains(("Colour", "type"), tokens);
        Assert.True(tokens.Contains(("String", "type")), string.Join(" ", tokens));
    }
}
