using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>A name that import gives to a type is a definition like any other, as far as the text says it.</summary>
public class TypeAliasTests
{
    private const string Uri = "file:///a.lsp";

    private static TestClient Open(string text)
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client;
    }

    private static string? Hover(string marked)
    {
        var at = new ReferencesTests.Marked(marked);
        using var client = Open(at.Text);
        return (string?)client.Request("textDocument/hover", ReferencesTests.Params(at))["result"]?["contents"]?["value"];
    }

    private static string[] Completions(string marked)
    {
        var at = new ReferencesTests.Marked(marked);
        using var client = Open(at.Text);
        return [.. client.Request("textDocument/completion", ReferencesTests.Params(at))["result"]!["items"]!.AsArray()
            .Select(i => (string)i!["label"]!)];
    }

    // Every place that a type's name is written, each marked where the alias is.
    private const string Everywhere = """
        (import System.Text.StringBuilder :as §SB^)
        (new §SB "a")
        (typeof §SB)
        (cast §SB nil)
        (as §SB nil)
        §SB:Empty
        §SB.Empty
        (§SB.Join ",")
        (System.Linq.Enumerable:Empty<§SB>)
        (.OfType<§SB> (list))
        (new System.Collections.Generic.List<§SB>)
        (try 1 (catch §SB e 2) (catch (or §SB System.Exception) e 3) (catch (§SB :Length 0) e 4))
        (mutable-set §SB)
        (mutable-dict (§SB int))
        (defclass C (:implements §SB (method M (this) §SB nil)) (field f §SB) (property P §SB) (method N (this (a §SB)) §SB a)
          (static S ((a §SB)) §SB a) (constructor (this (a §SB))))
        (definterface I (:extends §SB) (N (this (a §SB)) §SB) (property Q §SB get))
        (reify (:implements §SB (M (this) 1)))
        (defexception Boom :base §SB (a (b §SB)))
        (defunion-types U §SB System.String)
        (define (f x) (match x (§SB s) s (_ nil)))
        """;

    [Fact]
    public void EveryWritingOfAnAliasIsFound()
    {
        var at = new ReferencesTests.Marked(Everywhere);
        using var client = Open(at.Text);
        var parameters = ReferencesTests.Params(at, includeDeclaration: true);

        var places = client.Request("textDocument/references", parameters.DeepClone())["result"]!.AsArray()
            .Select(l => $"{(int)l!["range"]!["start"]!["line"]!}:{(int)l["range"]!["start"]!["character"]!}");

        Assert.Equal(at.Expected, places);
        parameters["newName"] = "Built";
        var edits = client.Request("textDocument/rename", parameters)["result"]!["changes"]![Uri]!.AsArray();
        Assert.Equal(at.Expected.Count, edits.Count);
        Assert.All(edits, e => Assert.Equal(2, (int)e!["range"]!["end"]!["character"]! - (int)e["range"]!["start"]!["character"]!));
    }

    [Theory]
    [InlineData("(import System.Math :as M)\n(M:Abs ^M:PI)", 0, 24)]
    [InlineData("(import System.Math :as M)\n^M.PI", 0, 24)]
    [InlineData("(import System.Math :as M)\n(new ^M)", 0, 24)]
    [InlineData("(import (System.Text StringBuilder))\n(new ^StringBuilder)", 0, 21)]
    public void GoesToTheImport(string marked, int line, int character)
    {
        var at = new ReferencesTests.Marked(marked);
        using var client = Open(at.Text);

        var start = client.Request("textDocument/definition", ReferencesTests.Params(at))["result"]!["range"]!["start"]!;

        Assert.Equal((line, character), ((int)start["line"]!, (int)start["character"]!));
    }

    [Theory]
    [InlineData("(import System.Math :as M)\n(new ^M)")]
    [InlineData("(import System.Math :as M)\n^M:PI")]
    [InlineData("(import System.Math :as M)\n(^M.Abs 1)")]
    [InlineData("(import System.Math :as ^M)")]
    public void HoverShowsTheImport(string marked) =>
        Assert.Equal("```lispish\n(import System.Math :as M)\n```\nimport", Hover(marked));

    [Theory]
    [InlineData("(import System.Math :as Maths)\n(Mat^", "Maths")]
    [InlineData("(import System.Math :as Maths)\n(new Mat^", "Maths")]
    [InlineData("(import (System.Text StringBuilder))\n(new StringB^", "StringBuilder")]
    [InlineData("(import System.Math :as M)\n(M:^", "Abs")]
    [InlineData("(import System.Math :as M)\nM.P^", "PI")]
    [InlineData("(import System.Math :as M)\nM:PI.ToS^", "ToString")]
    [InlineData("(import System.Math :as M)\nM.PI.ToS^", "ToString")]
    [InlineData("(import (System String))\n(String:^", "Join")]
    [InlineData("(import System.Text.StringBuilder :as SB)\n(define b (new SB))\n(.App^ b)\nb.App^", "Append")]
    [InlineData("(import System.Collections.Generic.List<> :as L)\n(define b (new L<int>))\nb.Cou^", "Count")]
    [InlineData("(import System.Math :as M)\n(import M :as N)\n(N:Ab^", "Abs")]
    [InlineData("(defclass Thing (static Make () Thing (new Thing)))\n(import Thing :as T)\n(T:^", "Make")]
    public void Completes(string marked, string offered) => Assert.Contains(offered, Completions(marked));

    [Fact]
    public void SignatureHelpKnowsAnAlias()
    {
        var at = new ReferencesTests.Marked("(import System.Math :as M)\n(M:Abs ^)");
        using var client = Open(at.Text);

        var result = client.Request("textDocument/signatureHelp", ReferencesTests.Params(at))["result"];

        Assert.Contains("Abs", (string)result!["signatures"]![0]!["label"]!);
    }

    [Fact]
    public void AnAliasIsColouredAsATypeWithItsMemberApart()
    {
        using var client = Open("(import System.Math :as M)\nM:PI\nM.PI\n(new M)");
        var data = client.Request("textDocument/semanticTokens/full", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })
            ["result"]!["data"]!.AsArray().Select(d => (int)d!).ToArray();
        var found = new List<string>();
        for (int i = 0, line = 0, character = 0; i < data.Length; i += 5)
        {
            if (data[i] > 0) (line, character) = (line + data[i], 0);
            character += data[i + 1];
            if (line > 0 && data[i + 3] != 5) found.Add($"{line}:{character}:{data[i + 2]} {data[i + 3]}");
        }

        // 4 is a type and 9 a property, as the legend lists them.
        Assert.Equal(["1:0:1 4", "1:2:2 9", "2:0:1 4", "2:2:2 9", "3:5:1 4"], found);
    }

    [Fact]
    public void AnAliasIsADocumentSymbol()
    {
        using var client = Open("(import System.Math :as M)");
        var symbols = client.Request("textDocument/documentSymbol", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!;

        Assert.Equal("M", (string)symbols[0]!["name"]!);
        Assert.Equal(5, (int)symbols[0]!["kind"]!);
    }

    [Fact]
    public void UsingAliasesEverywhereIsNoProblemToReport()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(import System.Math :as M)\n(import (System.Text StringBuilder))\n(println (M:Abs -1) M.PI (M.Abs 2) (new StringBuilder))");

        var published = client.Notification("textDocument/publishDiagnostics");

        Assert.Equal("[]", published["diagnostics"]?.ToJsonString() ?? published.ToJsonString());
    }

    [Theory]
    [InlineData("(import (System.Text StringBuilder))\n(new ^StringBuilder)", "Built", "the type's own name")]
    [InlineData("(import System.Math :as M)\n(new ^M)", "a.b", "cannot have a dot")]
    public void RefusesARenameThatWouldNotRead(string marked, string newName, string why)
    {
        var at = new ReferencesTests.Marked(marked);
        using var client = Open(at.Text);
        var parameters = ReferencesTests.Params(at);
        parameters["newName"] = newName;

        var response = client.Request("textDocument/rename", parameters);

        Assert.Contains(why, (string)response["error"]!["message"]!);
    }

    [Fact]
    public void AnAliasThatARequiredModuleExportsIsFollowed()
    {
        using var ws = new TempWorkspace(
            ("lib.lsp", "(module lib (export M))\n(import System.Math :as M)\n"),
            ("main.lsp", "(require \"lib.lsp\")\nM:Ab\n"),
            ("use.lsp", "(require \"lib.lsp\")\n(M:Abs -1)\nM.PI\n"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("main.lsp"), File.ReadAllText(Path.Combine(ws.Path, "main.lsp")));
        client.Open(ws.UriOf("use.lsp"), File.ReadAllText(Path.Combine(ws.Path, "use.lsp")));
        JsonObject At(string file, int line, int character) => new()
        {
            ["textDocument"] = TestClient.Uri(ws.UriOf(file)),
            ["position"] = TestClient.Position(line, character)
        };

        var definition = client.Request("textDocument/definition", At("use.lsp", 1, 1))["result"]!;
        var completions = client.Request("textDocument/completion", At("main.lsp", 1, 4))["result"]!["items"]!.AsArray();
        var rename = At("lib.lsp", 1, 24);
        client.Open(ws.UriOf("lib.lsp"), File.ReadAllText(Path.Combine(ws.Path, "lib.lsp")));
        rename["newName"] = "Maths";
        var renamed = client.Request("textDocument/rename", rename);
        Assert.Equal("", (string?)renamed["error"]?["message"] ?? "");
        var changes = renamed["result"]!["changes"]!;

        Assert.EndsWith("lib.lsp", (string)definition["uri"]!);
        Assert.Contains(completions, i => (string)i!["label"]! == "Abs");
        Assert.Equal(2, changes[ws.UriOf("use.lsp")]!.AsArray().Count);
    }

    [Fact]
    public void AShortAliasDoesNotHideNamesThatAreNotDefined()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(import System.Math :as M)\n(allMine M:PI)");

        var published = client.Notification("textDocument/publishDiagnostics");

        Assert.Contains("'allMine' is not defined", published.ToJsonString().Replace("\\u0027", "'"));
    }

    [Theory]
    [InlineData("(import System.Math :as M)\n(let (M \"abc\") M.Length)\n(new ^M)")]
    [InlineData("(import System.Math :as M)\n(define (f M) M.Length)\n(new ^M)")]
    public void RenamingAnAliasLeavesALocalOfTheSameName(string marked)
    {
        var at = new ReferencesTests.Marked(marked);
        using var client = Open(at.Text);
        var parameters = ReferencesTests.Params(at);
        parameters["newName"] = "Maths";

        var edits = client.Request("textDocument/rename", parameters)["result"]!["changes"]![Uri]!.AsArray();

        Assert.Equal(["0", "2"], edits.Select(e => $"{(int)e!["range"]!["start"]!["line"]!}").Order());
    }

    [Theory]
    [InlineData("(require \"b.lsp\")\nM:Ab", 4)]
    [InlineData("(require \"b.lsp\" :as b)\nb/M:Ab", 6)]
    [InlineData("(require \"b.lsp\" :refer (M))\nM:Ab", 4)]
    public void AnAliasIsFollowedThroughAModuleThatExportsItAgain(string main, int character) =>
        AssertOffersAbs("(module a (export M))\n(import System.Math :as M)",
            "(module b (export M))\n(require \"a.lsp\" :refer (M))", main, character);

    [Fact]
    public void AnAliasIsFollowedThroughLoads() =>
        AssertOffersAbs("(import System.Math :as M)", "(load \"a.lsp\")", "(load \"b.lsp\")\nM:Ab", 4);

    private static void AssertOffersAbs(string first, string second, string main, int character)
    {
        using var ws = new TempWorkspace(("a.lsp", first), ("b.lsp", second), ("main.lsp", main));
        using var client = new TestClient();
        client.Initialize(ws.RootUri);
        client.Open(ws.UriOf("main.lsp"), main);

        var items = client.Request("textDocument/completion", new JsonObject
        {
            ["textDocument"] = TestClient.Uri(ws.UriOf("main.lsp")),
            ["position"] = TestClient.Position(1, character)
        })["result"]!["items"]!.AsArray();

        Assert.Contains(items, i => (string)i!["label"]! == "Abs");
    }
}
