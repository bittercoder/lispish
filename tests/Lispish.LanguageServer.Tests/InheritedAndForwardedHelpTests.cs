using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class InheritedAndForwardedHelpTests
{
    private const string Uri = "file:///a.lsp";

    private const string ByLength = "(defclass ByLength (:implements System.Collections.Generic.IComparer<string> ";

    private static JsonNode? Request(string method, string textWithCursor, params (string Uri, string Text)[] others)
    {
        var offset = textWithCursor.IndexOf('|');
        var text = textWithCursor.Remove(offset, 1);
        using var client = new TestClient();
        client.Initialize();
        foreach (var other in others) client.Open(other.Uri, other.Text);
        client.Open(Uri, text);
        return client.Request(method, new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["position"] = TestClient.Position(
                text[..offset].Count(c => c == '\n'), offset - (text[..offset].LastIndexOf('\n') + 1))
        })["result"];
    }

    private static string Label(JsonNode? help) =>
        (string)help!["signatures"]![(int)help["activeSignature"]!]!["label"]!;

    [Fact]
    public void AMemberOfAnInterfaceHasSignatureHelp()
    {
        var help = Request("textDocument/signatureHelp", ByLength + "(Compare [this a b] |");

        Assert.Equal("(Compare [this x y] body...)", Label(help));
        Assert.Equal(1, (int)help!["activeParameter"]!);
        Assert.Equal("x:String, y:String → Int32", (string)help["signatures"]![0]!["documentation"]!);
    }

    [Fact]
    public void AMemberOfAnInterfaceIsCompletedAlone() =>
        Assert.Equal(["Compare"],
            Request("textDocument/completion", ByLength + "(Com|")!["items"]!.AsArray().Select(i => (string)i!["label"]!));

    [Theory]
    [InlineData("(spawn supervisor :one-for-one |", "(spawn supervisor strategy children [:max-restarts 3] [:per 5000])")]
    [InlineData("(defn worker [a b] a)\n(spawn worker |", "(spawn worker a b)")]
    [InlineData("(defserver counter (init [start] start))\n(spawn counter |", "(spawn counter start)")]
    public void ACallThatPassesArgumentsOnShowsTheParameters(string source, string label) =>
        Assert.Equal(label, Label(Request("textDocument/signatureHelp", source)));

    [Theory]
    [InlineData("(defn connect [host &key (port 80) secure] host)\n(connect \"a\" :secure |)", 2)]
    [InlineData("(make-array 3 |)", 1)]
    public void NamedParametersAreShownAsOptions(string source, int active)
    {
        var help = Request("textDocument/signatureHelp",
            source.StartsWith("(make", StringComparison.Ordinal) ? "(require lispish.common-lisp)\n" + source : source);

        Assert.DoesNotContain("&key", Label(help));
        Assert.Contains(" [:", Label(help));
        Assert.Equal(active, (int)help!["activeParameter"]!);
    }

    [Fact]
    public void TheFunctionMayBeFromAnotherFile() =>
        Assert.Equal("(spawn worker a b)", Label(Request("textDocument/signatureHelp",
            "(require work)\n(spawn worker |)",
            ("file:///work.lsp", "(module work (export worker))\n(defn worker [a b] a)"))));
}
