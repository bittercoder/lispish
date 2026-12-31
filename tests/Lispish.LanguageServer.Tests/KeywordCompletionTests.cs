using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class KeywordCompletionTests
{
    private const string Uri = "file:///a.lsp";

    private static JsonArray Items(string source)
    {
        var cursor = source.IndexOf('|');
        if (cursor < 0) cursor = source.Length;
        else source = source.Remove(cursor, 1);
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, source);
        return client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(source[..cursor].Count(c => c == '\n'), cursor - (source[..cursor].LastIndexOf('\n') + 1))
        })["result"]!["items"]!.AsArray();
    }

    private static List<string> Labels(string source) => [.. Items(source).Select(i => (string)i!["label"]!)];

    [Fact]
    public void AFormsKeywordsAreOfferedInIt()
    {
        Assert.Contains(":refer", Labels("(require \"lib.lsp\" :re"));
        Assert.Contains(":as", Labels("(require \"lib.lsp\" :"));
        Assert.Contains(":implements", Labels("(defclass shape (:imp"));
        Assert.Contains(":else", Labels("(match x :el"));
    }

    [Fact]
    public void AKeywordIsOfferedWhereOneIsStarted_AndWithTheColon()
    {
        var item = Items("(require \"lib.lsp\" :re").Single(i => (string?)i!["label"] == ":refer");
        Assert.Equal(19, (int?)item!["textEdit"]!["range"]!["start"]!["character"]);
        Assert.Equal(":refer", (string?)item["textEdit"]!["newText"]);
        Assert.Equal(12, (int?)item["kind"]); // value
    }

    [Fact]
    public void KeywordsUsedInTheTextAreOffered()
    {
        Assert.Contains(":priority", Labels("(def job (list :priority 1))\n(get job :pri"));
    }

    [Fact]
    public void AKeywordIsNotOfferedForAName() => Assert.DoesNotContain(":refer", Labels("(re"));

    [Fact]
    public void KeywordsAreNotOfferedForTheKeywordBeingTyped()
    {
        Assert.DoesNotContain(":zzz", Labels("(f :zz"));
    }

    [Fact]
    public void AnEnumValueSpelledAnotherWayIsNotFilteredOut()
    {
        var item = Items("(defenum Mode :ReadWrite)\n(defn f [(mode :type Mode)] mode)\n(f :read-w")
            .Single(i => (string?)i!["label"] == ":ReadWrite");
        Assert.Equal(":read-w", (string?)item!["filterText"]);
    }
}
