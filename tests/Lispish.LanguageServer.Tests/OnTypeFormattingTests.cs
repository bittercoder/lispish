using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class OnTypeFormattingTests
{
    private const string Uri = "file:///a.lsp";

    // The cursor is where the | is, just after the typed character. Returns the text with the edits applied.
    private static string Type(string textWithCursor, string typed)
    {
        var offset = textWithCursor.IndexOf('|');
        var text = textWithCursor.Remove(offset, 1);
        var line = text[..offset].Count(c => c == '\n');
        var character = offset - (text[..offset].LastIndexOf('\n') + 1);
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        var edits = client.Request("textDocument/onTypeFormatting", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(line, character),
            ["ch"] = typed,
            ["options"] = new JsonObject { ["tabSize"] = 2, ["insertSpaces"] = true }
        })["result"]!.AsArray();
        var lines = text.Split('\n');
        int Offset(JsonNode p) => lines.Take((int)p["line"]!).Sum(l => l.Length + 1) + (int)p["character"]!;
        foreach (var edit in edits.OrderByDescending(e => Offset(e!["range"]!["start"]!)))
            text = text[..Offset(edit!["range"]!["start"]!)] + (string)edit["newText"]! + text[Offset(edit["range"]!["end"]!)..];
        return text;
    }

    [Fact]
    public void TheCapabilityIsAdvertised()
    {
        using var client = new TestClient();
        var provider = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!["documentOnTypeFormattingProvider"]!;
        Assert.Equal("\n", (string?)provider["firstTriggerCharacter"]);
        Assert.Equal([")", "]", "}"], provider["moreTriggerCharacter"]!.AsArray().Select(t => (string?)t));
    }

    [Theory]
    [InlineData("(define (f x)\n|", "(define (f x)\n  ")]
    [InlineData("(define (f x)\n    |", "(define (f x)\n  ")] // the editor's guess is replaced
    [InlineData("(foo a\n|", "(foo a\n     ")] // arguments line up under the first
    [InlineData("(define x 1)\n|", "(define x 1)\n")]
    [InlineData("(define (f x)\n  (if x\n|", "(define (f x)\n  (if x\n      ")]
    [InlineData("(defn f [x]\n|", "(defn f [x]\n  ")]
    [InlineData("(let [x 1\n|", "(let [x 1\n      ")]
    [InlineData("(let [x 1]\n|", "(let [x 1]\n  ")]
    [InlineData("[1 2\n|", "[1 2\n ")]
    [InlineData("(def m {:a 1\n|", "(def m {:a 1\n        ")]
    [InlineData("(f \\( @a ~b\n|", "(f \\( @a ~b\n   ")]
    public void ANewLineIsIndentedAsTheFormatterWould(string text, string expected) =>
        Assert.Equal(expected, Type(text, "\n"));

    [Theory]
    [InlineData("#{1   2 3}|", "#{1 2 3}")]
    [InlineData("#{:a   :b}|", "#{:a :b}")]
    public void ASetIsFormattedWhenItIsClosed(string text, string expected) =>
        Assert.Equal(expected, Type(text, "}"));

    [Fact]
    public void ANewLineInsideAStringIsLeftAlone() =>
        Assert.Equal("(print \"a\n    b\")", Type("(print \"a\n    |b\")", "\n"));

    [Fact]
    public void ClosingTheOutermostBracketFormatsTheForm() =>
        Assert.Equal("(define (f x)\n  (+ x 1))", Type("(define (f x)\n      (+ x 1))|", ")"));

    [Fact]
    public void ClosingAnInnerBracketChangesNothing() =>
        Assert.Equal("(define (f x)\n      (+ x 1)", Type("(define (f x)\n      (+ x 1)|", ")"));

    [Fact]
    public void ClosingAFormOnALineWithAnotherLeavesTheOtherAlone() =>
        Assert.Equal("(a   b)(c d)", Type("(a   b)(c   d)|", ")"));

    [Theory]
    [InlineData("[1   2]|", "]", "[1 2]")]
    [InlineData("{:a   1}|", "}", "{:a 1}")]
    public void ClosingATopLevelVectorOrMapFormatsIt(string text, string typed, string expected) =>
        Assert.Equal(expected, Type(text, typed));
}
