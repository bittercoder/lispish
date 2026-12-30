using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

// The server's signature help is the one that the Playground and the REPL give.
public class SignatureSourceTests
{
    private const string Uri = "file:///a.lsp";

    // The cursor is where the | is.
    private static (string Text, int Offset) Cursor(string textWithCursor)
    {
        var offset = textWithCursor.IndexOf('|');
        return (textWithCursor.Remove(offset, 1), offset);
    }

    private static JsonNode? Request(TestClient client, string method, string text, int offset)
    {
        var line = text[..offset].Count(c => c == '\n');
        var character = offset - (text[..offset].LastIndexOf('\n') + 1);
        return client.Request(method, new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, character)
        })["result"];
    }

    private static JsonNode? Ask(string method, string textWithCursor)
    {
        var (text, offset) = Cursor(textWithCursor);
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return Request(client, method, text, offset);
    }

    private static string? Label(string textWithCursor)
    {
        var help = Ask("textDocument/signatureHelp", textWithCursor);
        return help is null ? null : (string?)help["signatures"]![(int)help["activeSignature"]!]!["label"];
    }

    private static void SameAsThePlayground(string textWithCursor)
    {
        var (text, offset) = Cursor(textWithCursor);
        var expected = new SignatureHelper(new Evaluator()).At(text, offset);
        Assert.NotNull(expected);
        Assert.Equal(expected.Label, Label(textWithCursor));
    }

    [Theory]
    [InlineData("(require lispish.frames :as f)\n(f/to-json df :|)")]
    [InlineData("(require lispish.frames :as f)\n(f/to-json df :|")]
    [InlineData("(require lispish.frames :as f)\n(defn main [df]\n  (f/to-json df :|")]
    [InlineData("(defn bar [frame &key (shape :records \"the shape\")] frame)\n(bar df :|)")]
    [InlineData("(defn bar [frame &key (shape :records \"the shape\")] frame)\n(bar df :|")]
    public void AKeywordBeingTypedKeepsTheHelp(string text) => SameAsThePlayground(text);

    [Theory]
    [InlineData("(defn f [a &key (port 80 \"the port\")] a)\n(f 1 |)", "(f a [:port 80])")]
    [InlineData("(defn f [a &key (port 80 \"the port\")] a)\n(f 1 |", "(f a [:port 80])")]
    [InlineData("(defn f [a &key (shape nil \"the shape\")] a)\n(f 1 |)", "(f a [:shape shape])")]
    public void OptionDescriptionsAreNotInTheSignatureLine(string text, string label) => Assert.Equal(label, Label(text));

    [Theory]
    [InlineData("(defn bad [a] (a :))\n(defn good [x y] x)\n(good |)")]
    [InlineData("(defn bad [a] (a :))\n(defn good [x y] x)\n(good |")]
    [InlineData("(defn bad [a]\n  (foo a\n\n(defn good [x y] x)\n(good |)")]
    [InlineData("(defn bad [a]\n  \"never ended\n\n(defn good [x y] x)\n(good |")]
    [InlineData("(defn good [x y] x)\n(defn bad [a] #<)\n(good |)")]
    public void ABrokenDefinitionElsewhereRemovesNoHelp(string text)
    {
        Assert.Equal("(good x y)", Label(text));
        SameAsThePlayground(text);
    }

    [Theory]
    [InlineData("(defn bad [x y] (x :))\n(bad |)")]
    [InlineData("(defn bad [x y]\n  (x y\n\n(bad |")]
    public void ADefinitionThatDoesNotParseKeepsItsSignature(string text)
    {
        Assert.Equal("(bad x y)", Label(text));
        SameAsThePlayground(text);
    }

    [Theory]
    [InlineData("(defclass Foo (|))")]
    [InlineData("(defclass Foo (|")]
    [InlineData("(defclass W (:extends System.IO.TextWriter (|)))")]
    [InlineData("(defn add [a b] a)\n(add (|))")]
    [InlineData("(defn add [a b] a)\n(add (|")]
    public void AnEmptyListHasTheHelpOfWhatIsAroundIt(string text) => SameAsThePlayground(text);
}
