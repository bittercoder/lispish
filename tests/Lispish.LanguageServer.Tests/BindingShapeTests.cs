using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>What an editor does with a macro of the file's own that declares names bound in turn.</summary>
public class BindingShapeTests
{
    private const string Uri = "file:///a.lsp";

    private const string InOrder =
        """
        (defmacro in-order [bindings & body]
          (declare (shape (:in-turn name value) & body))
          (cons 'let (cons bindings body)))

        """;

    private static JsonNode? Ask(string method, ReferencesTests.Marked at, Action<JsonObject>? also = null)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, at.Text);
        var parameters = ReferencesTests.Params(at, includeDeclaration: true);
        also?.Invoke(parameters);
        return client.Request(method, parameters)["result"];
    }

    // § marks each place that is found from ^.
    private static void Found(string macro, string marked)
    {
        var at = new ReferencesTests.Marked(macro + marked);
        Assert.Equal(at.Expected, Ask("textDocument/references", at)!.AsArray()
            .Select(l => $"{(int)l!["range"]!["start"]!["line"]!}:{(int)l["range"]!["start"]!["character"]!}"));
    }

    private static string[] Offered(string macro, string marked) =>
        [.. Ask("textDocument/completion", new ReferencesTests.Marked(macro + marked))!["items"]!.AsArray()
            .Select(i => (string)i!["label"]!)];

    [Fact]
    public void ANameIsSeenByTheLaterValuesAndTheBody()
    {
        Found(InOrder, "(in-order [§^total 1 more (+ §total 1)] (+ more §total))");
        Found(InOrder, "(def §total 0)\n(in-order [total §^total] total)");
    }

    [Fact]
    public void APatternsNamesAreBound()
    {
        Found(InOrder, "(in-order [[§^a b] [1 2] c §a] (+ §a b c))");
        Found(InOrder, "(in-order [{:keys [§^a] :as m} {}] (list §a m))");
        Found(InOrder, "(in-order [{:keys [a] :as §^m} {}] (list a §m))");
    }

    [Fact]
    public void CompletionOffersTheNamesBoundSoFar()
    {
        Assert.Contains("total", Offered(InOrder, "(in-order [total 1 more tot^] more)"));
        Assert.Contains("total", Offered(InOrder, "(in-order [total 1] tot^"));
        Assert.DoesNotContain("total", Offered(InOrder, "(in-order [total tot^"));
    }

    [Fact]
    public void RenameFollowsAName()
    {
        var at = new ReferencesTests.Marked(InOrder + "(in-order [^i 0 j i] (print i j))\n(print i)\n");
        var changes = Ask("textDocument/rename", at, p => p["newName"] = "n")!["changes"]![Uri]!.AsArray();
        Assert.Equal(["3:11", "3:17", "3:27"], changes
            .Select(c => $"{c!["range"]!["start"]!["line"]}:{c["range"]!["start"]!["character"]}").Order());
    }
}
