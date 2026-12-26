using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class RangeFormattingTests
{
    private const string Uri = "file:///a.lsp";

    // Applies the edits the server returns, as a client would.
    private static string Format(string text, (int Line, int Character) start, (int Line, int Character) end, out int edits)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        var result = client.Request("textDocument/rangeFormatting", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["range"] = new JsonObject { ["start"] = TestClient.Position(start.Line, start.Character), ["end"] = TestClient.Position(end.Line, end.Character) },
            ["options"] = new JsonObject { ["tabSize"] = 2, ["insertSpaces"] = true }
        })["result"]!.AsArray();
        edits = result.Count;
        var lines = text.Split('\n');
        int Offset(JsonNode p) => lines.Take((int)p["line"]!).Sum(l => l.Length + 1) + (int)p["character"]!;
        foreach (var edit in result.OrderByDescending(e => Offset(e!["range"]!["start"]!)))
            text = text[..Offset(edit!["range"]!["start"]!)] + (string)edit["newText"]! + text[Offset(edit["range"]!["end"]!)..];
        return text;
    }

    [Fact]
    public void TheCapabilityIsAdvertised()
    {
        using var client = new TestClient();
        var result = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!;
        Assert.Equal(true, (bool?)result["capabilities"]!["documentRangeFormattingProvider"]);
    }

    [Fact]
    public void OnlyTheFormUnderTheRangeIsFormatted()
    {
        const string text = "(def   a\n 1)\n(def   b\n 2)\n(def   c\n 3)\n";
        var formatted = Format(text, (2, 3), (2, 5), out _);
        Assert.Equal("(def   a\n 1)\n(def b\n  2)\n(def   c\n 3)\n", formatted);
    }

    [Fact]
    public void ARangeAcrossFormsFormatsEachOfThem()
    {
        const string text = "(def   a\n 1)\n(def   b\n 2)\n(def   c\n 3)\n";
        var formatted = Format(text, (1, 0), (2, 3), out _);
        Assert.Equal("(def a\n  1)\n(def b\n  2)\n(def   c\n 3)\n", formatted);
    }

    [Fact]
    public void TheEditsAreMinimal()
    {
        var formatted = Format("(defn f [x]\n(+ x 1))\n", (0, 0), (1, 5), out var edits);
        Assert.Equal("(defn f [x]\n  (+ x 1))\n", formatted);
        Assert.Equal(1, edits);
    }

    [Fact]
    public void AFormThatIsAlreadyFormattedNeedsNoEdits()
    {
        Format("(def x 1)\n(def   y 2)\n", (0, 0), (0, 4), out var edits);
        Assert.Equal(0, edits);
    }

    [Fact]
    public void AnIndentedFormKeepsItsIndent()
    {
        var formatted = Format("  (def   x   1)\n", (0, 6), (0, 6), out _);
        Assert.Equal("  (def x 1)\n", formatted);
    }

    [Fact]
    public void ARangeBetweenFormsChangesNothing()
    {
        Format("(def   a 1)\n\n(def   b 2)\n", (1, 0), (1, 0), out var edits);
        Assert.Equal(0, edits);
    }

    [Fact]
    public void AFormThatIsNotClosedIsLeftAloneButOthersAreFormatted()
    {
        var formatted = Format("(def   a 1)\n(def   b", (0, 0), (1, 5), out _);
        Assert.Equal("(def a 1)\n(def   b", formatted);
    }

    [Fact]
    public void CommentsInsideAFormAreKept()
    {
        var formatted = Format("(def   x\n; note\n  1)\n", (0, 2), (0, 2), out _);
        Assert.Contains("; note", formatted);
        Assert.StartsWith("(def x", formatted);
    }
}
