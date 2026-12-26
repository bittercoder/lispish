using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class RenameTests
{
    private const string Uri = "file:///a.lsp";

    private static (TestClient Client, ReferencesTests.Marked At) Open(string marked)
    {
        var at = new ReferencesTests.Marked(marked);
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, at.Text);
        return (client, at);
    }

    private static JsonNode Prepare(string marked)
    {
        var (client, at) = Open(marked);
        using (client) return client.Request("textDocument/prepareRename", ReferencesTests.Params(at));
    }

    private static JsonNode Rename(string marked, string newName)
    {
        var (client, at) = Open(marked);
        using (client)
        {
            var p = ReferencesTests.Params(at);
            p["newName"] = newName;
            return client.Request("textDocument/rename", p);
        }
    }

    // Applies the edits of a successful rename to the text.
    internal static string Renamed(string marked, string newName)
    {
        var response = Rename(marked, newName);
        Assert.Null(response["error"]);
        var text = new ReferencesTests.Marked(marked).Text;
        var lines = text.Split('\n');
        var starts = new int[lines.Length];
        for (var i = 1; i < lines.Length; i++) starts[i] = starts[i - 1] + lines[i - 1].Length + 1;
        int Offset(JsonNode p) => starts[(int)p["line"]!] + (int)p["character"]!;
        var edits = response["result"]!["changes"]![Uri]!.AsArray()
            .Select(e => (Start: Offset(e!["range"]!["start"]!), End: Offset(e["range"]!["end"]!), Text: (string)e["newText"]!))
            .OrderByDescending(e => e.Start);
        foreach (var e in edits) text = text[..e.Start] + e.Text + text[e.End..];
        return text;
    }

    private static void Refused(string marked, string newName, string messagePart)
    {
        var response = Rename(marked, newName);
        Assert.NotNull(response["error"]);
        Assert.Contains(messagePart, (string)response["error"]!["message"]!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AdvertisesRenameWithPrepare()
    {
        using var client = new TestClient();
        var capabilities = client.Request("initialize", new JsonObject { ["processId"] = null, ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!;
        Assert.Equal(true, (bool?)capabilities["renameProvider"]!["prepareProvider"]);
    }

    [Fact]
    public void PrepareGivesTheRangeAndPlaceholder()
    {
        var result = Prepare("(define (f x) (+ x^ 1))")["result"]!;
        Assert.Equal("x", (string)result["placeholder"]!);
        Assert.Equal(17, (int)result["range"]!["start"]!["character"]!);
        Assert.Equal(18, (int)result["range"]!["end"]!["character"]!);
    }

    [Theory]
    [InlineData("(^if a b c)")]
    [InlineData("(+ ^a 1)")]
    [InlineData("(f ^:key)")]
    [InlineData("(f ^42)")]
    [InlineData("(f \"^text\")")]
    [InlineData("(f ^nil)")]
    [InlineData("(f)^ ")]
    [InlineData("(System.Math:^Abs 1)")]
    [InlineData("(m/^f 1)")]
    [InlineData("(f '^x)")]
    public void PrepareRefusesWhatCannotBeRenamed(string marked)
    {
        var response = Prepare(marked);
        Assert.True(response["error"] is not null || response["result"] is null);
    }

    [Fact]
    public void PrepareRefusesWithAMessage()
        => Assert.NotNull(Prepare("(define (f x) (^map f x))")["error"]?["message"]);

    [Fact]
    public void RenamesAParameterAndItsUses()
        => Assert.Equal("(define (f y) (+ y (* y 2)))", Renamed("(define (f ^x) (+ x (* x 2)))", "y"));

    [Fact]
    public void ALocalRenameLeavesOtherScopesAlone()
        => Assert.Equal("(define x 1)\n(define (f y) y)\nx", Renamed("(define x 1)\n(define (f ^x) x)\nx", "y"));

    [Fact]
    public void RenamesAGlobalEverywhereItIsNotShadowed()
        => Assert.Equal("(define (cube n) 1)\n(cube 2)\n(define (g square) square)\n(map cube xs)",
            Renamed("(define (^square n) 1)\n(square 2)\n(define (g square) square)\n(map square xs)", "cube"));

    [Fact]
    public void ReturnsEditsForTheDocument()
    {
        var edits = Rename("(define (f ^x) x)", "y")["result"]!["changes"]![Uri]!.AsArray();
        Assert.Equal(2, edits.Count);
        Assert.All(edits, e => Assert.Equal("y", (string)e!["newText"]!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("(a)")]
    [InlineData("42")]
    [InlineData(":key")]
    [InlineData("nil")]
    [InlineData("true")]
    [InlineData("a:b")]
    [InlineData("m/a")]
    [InlineData("\"s\"")]
    [InlineData("a;b")]
    [InlineData("'a")]
    public void RefusesNamesThatAreNotSymbols(string newName)
        => Refused("(define (f ^x) x)", newName, "name");

    [Fact]
    public void RefusesANameInTheSameScope()
        => Refused("(define (f ^x y) (+ x y))", "y", "y");

    [Fact]
    public void RefusesANameThatWouldCaptureAUse()
        => Refused("(define y 1)\n(define (f ^x) (+ x y))", "y", "capture");

    [Fact]
    public void RefusesANameThatWouldBeShadowedAtAUse()
        => Refused("(define (^f) 1)\n(define (g f2) (f))", "f2", "f2");

    [Fact]
    public void RefusesAGlobalThatWouldBeCapturedByALocal()
        => Refused("(define ^x 1)\n(let (y 2) x)", "y", "y");

    [Fact]
    public void RefusesAGlobalNameThatIsAlreadyDefined()
        => Refused("(define ^x 1)\n(define y 2)", "y", "y");

    [Fact]
    public void RefusesABuiltInName()
        => Refused("(define (f ^x) x)", "if", "built-in");

    [Fact]
    public void AllowsRenamingToItself()
        => Assert.Equal("(define (f x) x)", Renamed("(define (f ^x) x)", "x"));

    [Fact]
    public void AllowsAnInnerNameThatOnlyHidesAnUnusedOuterOne()
        => Assert.Equal("(define y 1)\n(define (f z) z)", Renamed("(define y 1)\n(define (f ^x) x)", "z"));
}
