using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>What the editor says of the forms and literals from before 0.6.0, and the rewrite it offers.</summary>
public class OldFormQuickFixTests
{
    private const string Uri = "file:///a.lsp";

    private static (JsonArray Diagnostics, JsonArray Actions) Open(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        var published = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray();
        var actions = client.Request("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(Uri),
            ["range"] = new JsonObject
            {
                ["start"] = TestClient.Position(0, 0),
                ["end"] = TestClient.Position(100, 0)
            },
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() }
        })["result"]!.AsArray();
        return (published, new JsonArray([.. actions.Where(a => (string?)a!["kind"] == "quickfix").Select(a => a!.DeepClone())]));
    }

    // Every test's code is one line.
    private static string Apply(string text, JsonNode action)
    {
        foreach (var edit in action["edit"]!["changes"]![Uri]!.AsArray()
                     .OrderByDescending(e => (int)e!["range"]!["start"]!["character"]!))
            text = text[..(int)edit!["range"]!["start"]!["character"]!] + (string)edit["newText"]!
                + text[(int)edit["range"]!["end"]!["character"]!..];
        return text;
    }

    [Theory]
    [InlineData("(define limit 10)", "(def limit 10)")]
    [InlineData("(define (add a b) (+ a b))", "(defn add [a b] (+ a b))")]
    [InlineData("(print (map (lambda (x) x) [1]))", "(print (map (fn [x] x) [1]))")]
    [InlineData("(print (map (=> x x) [1]))", "(print (map (fn [x] x) [1]))")]
    [InlineData("(defn add (a b) (+ a b))", "(defn add [a b] (+ a b))")]
    [InlineData("(print (let ((x 1)) x))", "(print (let [x 1] x))")]
    [InlineData("(print #(1 2))", "(print [1 2])")]
    [InlineData("(print #\\a)", "(print \\a)")]
    public void AnOldFormIsReportedWithARewrite(string text, string corrected)
    {
        var (diagnostics, actions) = Open(text);

        // As running it does.
        Assert.Equal(1, (int)Assert.Single(diagnostics)!["severity"]!);
        Assert.Equal(corrected, Apply(text, Assert.Single(actions)!));
    }

    [Theory]
    [InlineData("(require lispish.common-lisp)\n(define (f x) x)")]
    [InlineData("(require lispish.common-lisp)\n(print #(1 2))")]
    public void CommonLispKeepsThem(string text) => Assert.Empty(Open(text).Diagnostics);
}
