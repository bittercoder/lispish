using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>What an editor does with a macro of the file's own that declares names bound in turn.</summary>
[LooseByDefault]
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

    [Theory]
    [InlineData(InOrder, "(in-order [walk (fn [] (walk))] walk)")]
    [InlineData("", "(loop [walk (fn [] (walk))] walk)")]
    [InlineData("", "(for [walk (fn [] (walk))] walk)")]
    public void AFunctionDoesNotSeeTheNameItIsBoundTo(string macro, string code)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, macro + "(defn f [] " + code + ")\n");
        var problem = Assert.Single(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray())!;
        Assert.Equal("'walk' is not defined", (string)problem["message"]!);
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

    private const string Across =
        """
        (defmacro across [bindings body]
          (declare (shape (:in-turn name source :when :while :let) body))
          (list 'for bindings body))

        """;

    [Fact]
    public void ModifiersSeeTheNamesBeforeThemAndLetBindsMore()
    {
        Found(Across, "(across [§^x xs :when (pos? §x) :let [y §x] z [§x y]] (list §x y z))");
        Found(Across, "(across [x xs :let [[§^a b] x] :while (pos? §a)] (+ §a b))");
        Assert.Contains("total", Offered(Across, "(across [x xs :let [total x] :when tot^] 1)"));
        Assert.Contains("total", Offered(Across, "(across [x xs :let [total x other tot^]] 1)"));
        Assert.DoesNotContain("other", Offered(Across, "(across [x xs :let [total x other oth^]] 1)"));
    }

    [Fact]
    public void CompletionOffersTheModifiers()
    {
        var offered = Offered(Across, "(across [x xs :^] x)");
        Assert.Contains(":when", offered);
        Assert.Contains(":let", offered);
    }

    [Theory]
    [InlineData(Across, "(across [x] x)", "x has no source after it")]
    [InlineData("", "(for [x] x)", "x has no collection after it")]
    [InlineData("", "(doseq [x [1] :unless x] x)", ":unless is not a modifier")]
    public void BindingsWrittenWronglyAreReportedWithoutRunning(string macro, string code, string message)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, macro + "(defn f [] " + code + ")\n");
        var problem = Assert.Single(client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray())!;
        Assert.StartsWith(message, (string)problem["message"]!);
    }
}
