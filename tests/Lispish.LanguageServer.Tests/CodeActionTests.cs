using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class CodeActionTests
{
    private const string Uri = "file:///a.lsp";

    private static JsonArray Actions(string text, int line, int character, int? endLine = null, int? endCharacter = null)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client.Request("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["range"] = new JsonObject
            {
                ["start"] = TestClient.Position(line, character),
                ["end"] = TestClient.Position(endLine ?? line, endCharacter ?? character)
            },
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() }
        })["result"]!.AsArray();
    }

    private static string Apply(string text, JsonNode action)
    {
        var edits = action["edit"]!["changes"]![Uri]!.AsArray();
        var lines = text.Split('\n');
        int Offset(JsonNode p) => lines.Take((int)p["line"]!).Sum(l => l.Length + 1) + (int)p["character"]!;
        foreach (var edit in edits.OrderByDescending(e => Offset(e!["range"]!["start"]!)))
            text = text[..Offset(edit!["range"]!["start"]!)] + (string)edit["newText"]! + text[Offset(edit["range"]!["end"]!)..];
        return text;
    }

    private static JsonNode? Titled(JsonArray actions, string start) =>
        actions.FirstOrDefault(a => ((string)a!["title"]!).StartsWith(start, StringComparison.Ordinal));

    [Fact]
    public void TheCapabilityIsAdvertised()
    {
        using var client = new TestClient();
        var capabilities = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!;
        Assert.Equal(["quickfix", "refactor.rewrite"], capabilities["codeActionProvider"]!["codeActionKinds"]!.AsArray().Select(k => (string?)k));
    }

    [Fact]
    public void AnUnterminatedStringCanBeClosedAtTheEndOfItsLine()
    {
        const string text = "(print \"hello)\n(print 2)";
        var fix = Titled(Actions(text, 0, 7), "Close the string")!;
        Assert.Equal("quickfix", (string?)fix["kind"]);
        Assert.Equal("(print \"hello\")\n(print 2)", Apply(text, fix));
    }

    [Fact]
    public void AnUnterminatedStringIsNotOfferedAwayFromIt() =>
        Assert.Null(Titled(Actions("(print 1)\n(print \"hello)\n(print 2)", 0, 2), "Close the string"));

    [Fact]
    public void AnUnterminatedBlockCommentCanBeClosedAtTheEnd()
    {
        const string text = "(define x 1)\n#| a note\n(define y 2)";
        var fix = Titled(Actions(text, 1, 1), "Close the block comment")!;
        Assert.Equal("quickfix", (string?)fix["kind"]);
        Assert.Equal("(define x 1)\n#| a note\n(define y 2) |#", Apply(text, fix));
    }

    [Fact]
    public void AMissingCloseBracketAtTheEndCanBeAdded()
    {
        const string text = "(define x (+ 1 2)";
        var fix = Titled(Actions(text, 0, 0), "Add the missing )")!;
        Assert.Equal("quickfix", (string?)fix["kind"]);
        Assert.Equal("(define x (+ 1 2))", Apply(text, fix));
    }

    [Fact]
    public void AMissingCloseBracketWhereTheIndentationShowsIsAddedThere()
    {
        const string text = "(define (f x)\n  (+ x 1)\n(define y 2)";
        var fix = Titled(Actions(text, 0, 0), "Add the missing )")!;
        Assert.Equal("(define (f x)\n  (+ x 1))\n(define y 2)", Apply(text, fix));
    }

    [Fact]
    public void TheFixIsOfferedWhereTheBracketIsMissingToo()
    {
        const string text = "(define (f x)\n  (+ x 1)\n(define y 2)";
        Assert.NotNull(Titled(Actions(text, 1, 9), "Add the missing )"));
    }

    [Fact]
    public void AStrayCloseBracketCanBeRemoved()
    {
        const string text = "(+ 1 2))";
        var fix = Titled(Actions(text, 0, 7), "Remove the extra )")!;
        Assert.Equal("(+ 1 2)", Apply(text, fix));
    }

    [Fact]
    public void NoFixesAreOfferedAwayFromTheError() =>
        Assert.Null(Titled(Actions("(define a 1)\n(define b 2)\n(+ 1 2))", 0, 3), "Remove"));

    private const string Module = "(module m (export shout))\n(define (excite s) s)\n(define (shout s) s)\n";

    [Fact]
    public void AnUnexportedDefinitionCanBeAddedToTheExportList()
    {
        var fix = Titled(Actions(Module, 1, 10), "Add 'excite' to the export list")!;
        Assert.Equal("quickfix", (string?)fix["kind"]);
        Assert.Equal("(module m (export shout excite))\n(define (excite s) s)\n(define (shout s) s)\n", Apply(Module, fix));
    }

    [Fact]
    public void AnEmptyExportListGetsTheName()
    {
        const string text = "(module m (export))\n(define (excite s) s)\n";
        Assert.Equal("(module m (export excite))\n(define (excite s) s)\n", Apply(text, Titled(Actions(text, 1, 1), "Add 'excite'")!));
    }

    [Fact]
    public void AnExportedDefinitionNeedsNoExport() => Assert.Null(Titled(Actions(Module, 2, 10), "Add"));

    [Fact]
    public void AFileWithoutAModuleNeedsNoExport() => Assert.Null(Titled(Actions("(define (f) 1)", 0, 3), "Add"));

    [Fact]
    public void AFormCanBeFormatted()
    {
        const string text = "(define   x\n 1)\n(define   y 2)\n";
        var action = Titled(Actions(text, 0, 3), "Format this form")!;
        Assert.Equal("refactor.rewrite", (string?)action["kind"]);
        Assert.Equal("(define x\n  1)\n(define   y 2)\n", Apply(text, action));
    }

    [Fact]
    public void AFormThatIsFormattedHasNoFormatAction() => Assert.Null(Titled(Actions("(define x 1)\n", 0, 3), "Format"));
}
