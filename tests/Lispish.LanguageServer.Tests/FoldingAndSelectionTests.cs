using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class FoldingAndSelectionTests
{
    private const string Uri = "file:///a.lsp";

    private static TestClient Open(string text)
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client;
    }

    private static string[] Folds(string text)
    {
        using var client = Open(text);
        var result = client.Request("textDocument/foldingRange", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!;
        return [.. result.AsArray().Select(r => $"{(int)r!["startLine"]!}-{(int)r["endLine"]!}{((string?)r["kind"] is { } k ? " " + k : "")}")];
    }

    // Each range of the chain from the innermost out, as line:character-line:character.
    private static string[] Select(string text, int line, int character)
    {
        using var client = Open(text);
        var result = client.Request("textDocument/selectionRange", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["positions"] = new JsonArray(TestClient.Position(line, character))
        })["result"]!.AsArray();
        var chain = new List<string>();
        for (JsonNode? range = result[0]; range is not null; range = range["parent"])
        {
            var r = range["range"]!;
            chain.Add($"{(int)r["start"]!["line"]!}:{(int)r["start"]!["character"]!}-{(int)r["end"]!["line"]!}:{(int)r["end"]!["character"]!}");
        }

        return [.. chain];
    }

    [Fact]
    public void TheOutermostSelectionRangeHasNoParentKey()
    {
        using var client = Open("(a (b c))");
        var result = client.Request("textDocument/selectionRange", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["positions"] = new JsonArray(TestClient.Position(0, 5))
        })["result"]!.AsArray();
        var outer = result[0]!;
        while (outer["parent"] is { } up) outer = up;
        Assert.False(outer.AsObject().ContainsKey("parent"));
    }

    [Fact]
    public void TheCapabilitiesAreAdvertised()
    {
        using var client = new TestClient();
        var capabilities = client.Request("initialize", new JsonObject { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!;
        Assert.Equal(true, (bool?)capabilities["foldingRangeProvider"]);
        Assert.Equal(true, (bool?)capabilities["selectionRangeProvider"]);
    }

    [Fact]
    public void ListsOverSeveralLinesFold() =>
        Assert.Equal(["0-3", "1-2"], Folds("(define (f x)\n  (let ((y 1))\n    y)\n  )\n(g 1)\n").OrderBy(f => f).ToArray());

    [Fact]
    public void AListOnOneLineDoesNotFold() => Assert.Empty(Folds("(define x 1)\n(+ 1 2)"));

    [Fact]
    public void AnUnclosedListFoldsToTheEnd() => Assert.Equal(["0-2"], Folds("(define (f)\n  1\n  2"));

    [Fact]
    public void BlockCommentsFold() => Assert.Equal(["0-2 comment"], Folds("#| a\n b\n c |#\n(f)"));

    [Fact]
    public void AStringOverSeveralLinesFolds() => Assert.Equal(["0-2"], Folds("\"x\ny\nz\""));

    [Fact]
    public void RunsOfLineCommentsFoldTogether() =>
        Assert.Equal(["0-2 comment"], Folds(";; one\n;; two\n;; three\n(+ 1 2)\n; lone\n(+ 3 4)"));

    [Fact]
    public void SelectionGrowsFromTheAtomThroughEachList() =>
        Assert.Equal(["0:17-0:18", "0:15-0:20", "0:14-0:21", "0:1-0:21", "0:0-0:22"], Select("(define (f x) (+ x 1))", 0, 17));

    [Fact]
    public void SelectionInAStringStartsWithTheString() =>
        Assert.Equal(["0:3-0:10", "0:1-0:10", "0:0-0:11"], Select("(f \"a b c\")", 0, 6));

    [Fact]
    public void SelectionInACommentIsTheComment() =>
        Assert.Equal(["1:0-1:7"], Select("(f 1)\n; hello\n(g)", 1, 3));

    [Fact]
    public void SelectionAtTheTopLevelIsEmptyAtTheCursor() =>
        Assert.Equal(["1:0-1:0"], Select("(f 1)\n\n(g)", 1, 0));

    [Fact]
    public void SelectionOnAMultiLineFormWalksOut() =>
        Assert.Equal(["1:2-1:3", "1:2-1:5", "1:1-1:6", "0:1-2:3", "0:0-2:4"], Select("(a\n (b c)\n  d)", 1, 2));
}
