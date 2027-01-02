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

    [Theory]
    [InlineData("(defn good \"Adds.\" [x y] x)\n(defn bad [a] (a :))\n(go|od 1 2)")]
    [InlineData("(defn good \"Adds.\" [x y] x)\n(defn bad [a]\n  (a\n\n(go|od 1 2)")]
    public void HoverSurvivesABrokenDefinition(string text) =>
        Assert.Contains("(defn good", Ask("textDocument/hover", text)!.ToJsonString());

    [Theory]
    [InlineData("(require \"lib.lsp\" :refer (area))\n(defn bad [a] (a :))\n(area 1 |)")]
    [InlineData("(require \"lib.lsp\" :refer (area))\n(defn bad [a]\n  (a\n\n(area 1 |")]
    [InlineData("(require \"lib.lsp\" :refer (area))\n(defn bad []\n  (area 1 :|")]
    public void AFunctionOfAnotherFileKeepsItsHelp(string textWithCursor)
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export area))\n(defn area [width &key (unit :m \"the unit\")] width)\n(defn broken [a] (a :))"));
        var (text, offset) = Cursor(textWithCursor);
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("main.lsp"), text);
        var line = text[..offset].Count(c => c == '\n');
        var help = client.Request("textDocument/signatureHelp", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(ws.UriOf("main.lsp")),
            ["position"] = TestClient.Position(line, offset - (text[..offset].LastIndexOf('\n') + 1))
        })["result"];
        Assert.Equal("(area width [:unit :m])", (string?)help?["signatures"]![0]!["label"]);
    }

    [Fact]
    public void NothingIsJudgedAgainstADefinitionThatDoesNotParse()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export area))\n(defn area [width] (width :))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("main.lsp"), "(require \"lib.lsp\" :refer (area))\n(area 1 2 3)");
        var found = Assert.Single(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray());
        Assert.StartsWith("require: lib.lsp does not parse", (string?)found!["message"]);
    }

    [Fact]
    public void IndentingAfterAnUnfinishedDefinitionDoesNotFail()
    {
        const string text = "(defn a []\n  (foo\n\n(defn b []\n";
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        var response = client.Request("textDocument/onTypeFormatting", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(4, 0),
            ["ch"] = "\n",
            ["options"] = new JsonObject()
        });
        Assert.Null(response["error"]);
    }

    [Fact]
    public void AHalfWrittenFileHasNoReferenceCounts()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(defn f [] 1)\n(f)\n(defn g [] (");
        var lenses = client.Request("textDocument/codeLens", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!;
        Assert.Empty(lenses.AsArray());
    }

    [Fact]
    public void ARenameIsRefusedWhileTheDefiningFileDoesNotParse()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export area))\n(defn area [w] w)\n(defn x [a] (a :))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("main.lsp"), "(require \"lib.lsp\")\n(area 1)");
        var response = client.Request("textDocument/rename", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(ws.UriOf("main.lsp")),
            ["position"] = TestClient.Position(1, 2),
            ["newName"] = "size"
        });
        Assert.NotNull(response["error"]);
    }

    [Theory]
    [InlineData("(defunion Shape (circle r) (square :)")]
    [InlineData("(defunion Shape (circle r) (square s))\n(require :)")]
    public void TypingInAModuleKeepsWhatItLastGaveOthers(string typed)
    {
        const string module = "(module lib (export circle))\n";
        using var ws = new TempWorkspace(("lib.lsp", module + "(defunion Shape (circle r) (square s))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("lib.lsp"), module + "(defunion Shape (circle r) (square s))");
        client.Open(ws.UriOf("main.lsp"), "(require \"lib.lsp\" :refer (circle))\n(circle 1)");
        client.Notify("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = ws.UriOf("lib.lsp"), ["version"] = 2 },
            ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = module + typed })
        });
        var help = client.Request("textDocument/definition", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(ws.UriOf("main.lsp")),
            ["position"] = TestClient.Position(1, 2)
        })["result"];
        Assert.NotNull(help);
    }
}
