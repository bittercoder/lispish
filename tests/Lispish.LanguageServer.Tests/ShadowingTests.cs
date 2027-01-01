using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>The warning for a definition that hides a built-in form, and what the tools make of one.</summary>
public class ShadowingTests
{
    private const string Uri = "file:///a.lsp";

    private static List<JsonNode> Diagnose(string text)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray().Select(d => d!)];
    }

    private static List<JsonNode> Of(string text, string code = "shadowed-form") =>
        [.. Diagnose(text).Where(d => (string?)d["code"] == code)];

    [Theory]
    [InlineData("(defn and [a b] (list a b))\n(and 1 2)")]
    [InlineData("(def cond 1)\ncond")]
    [InlineData("(defmacro or [x] x)\n(or 1)")]
    [InlineData("(defn f [new] (new 1))\n(f (fn [x] x))")]
    [InlineData("(let [let (fn [x] x)] (let 2))")]
    public void ADefinitionThatHidesAFormIsAWarning(string source)
    {
        var found = Assert.Single(Of(source));
        Assert.Equal(2, (int?)found["severity"]);
        Assert.Contains("hides the built-in form", (string?)found["message"]);
    }

    [Theory]
    [InlineData("(defn f [new types] (list new types))\n(f 1 2)")]
    [InlineData("(defn map [f xs] (list f xs))\n(map 1 2)")]
    [InlineData("(and 1 2)\n(lisp/and 1 2)\n(lisp/map inc (list 1))")]
    public void NothingElseIs(string source)
    {
        Assert.Empty(Of(source));
        Assert.Empty(Of(source, "undefined-symbol"));
    }

    // A module's export is reached by its module's name, as in m/cond.
    [Theory]
    [InlineData("(module m (export cond))\n(defn cond [x] x)", 0)]
    [InlineData("(module m (export cond))\n(defn cond [x] x)\n(cond true)", 1)]
    [InlineData("(module m (export f))\n(defn cond [x] x)\n(defn f [] 1)", 1)]
    public void AnExportThatItsModuleNeverCallsIsNot(string source, int warnings) =>
        Assert.Equal(warnings, Of(source).Count);

    // The name is bare where it is referred, so there it does hide the form.
    [Theory]
    [InlineData("(require \"m.lsp\" :refer (cond))", 1)]
    [InlineData("(require \"m.lsp\" :refer (cond) :rename ((cond choose)))", 0)]
    [InlineData("(require \"m.lsp\" :refer (f) :rename ((f cond)))", 1)]
    [InlineData("(require \"m.lsp\" :as m)", 0)]
    [InlineData("(require \"m.lsp\" :refer (f) :rename ((f a) (f cond)))", 1)]
    public void AReferredNameThatHidesAFormIsAWarning(string require, int warnings)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "m.lsp"), "(module m (export cond f))\n(defn cond [x] x)\n(defn f [] 1)");
            var main = Path.Combine(folder.FullName, "main.lsp");
            File.WriteAllText(main, require);
            var server = Server.ForCheck(() => new Evaluator());
            server.Reach(main);

            Assert.Equal(warnings, server.Check(main).Item2.Count(f => f.Code == "shadowed-form"));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("(def if 1)")]
    [InlineData("(defn f [do] do)\n(f 1)")]
    [InlineData("(def lisp/map 1)")]
    [InlineData("(let [try 1] try)")]
    public void AReservedNameIsReportedOnce(string source) => Assert.Single(Of(source, "bad-form"));

    // The program's own function is called, so nothing is said of how the form is written.
    [Theory]
    [InlineData("(defn let [x] x)\n(let 1)")]
    [InlineData("(defn cond [x] x)\n(cond true)")]
    public void AHiddenFormIsNotCheckedAsOne(string source) => Assert.Empty(Of(source, "bad-form"));

    [Theory]
    [InlineData("(lisp/let [a 1] a)")]
    [InlineData("(lisp/let [a 1] (+ a 1))\n")]
    [InlineData("(lisp/defn f [x] x)\n(f 1)")]
    [InlineData("(lisp/def v (lisp/fn [x] x))\n(v 1)")]
    [InlineData("(lisp/import System.Text.StringBuilder :as SB)\n(new SB)")]
    public void LispSlashBindsAsTheFormDoes(string source) => Assert.Empty(Of(source, "undefined-symbol"));

    [Fact]
    public void ANameBoundByAHiddenFormIsNotBound() =>
        Assert.NotEmpty(Of("(defn let [x y] y)\n(let [a 1] a)", "undefined-symbol"));

    [Theory]
    [InlineData("(require \"m\" :refer (let))\n(let 1)")]
    [InlineData("(require \"m\" :refer (first) :rename ((first cond)))\n(cond true)")]
    [InlineData("(do (require \"m\" :refer (let)))\n(let 1)")]
    public void AReferredNameIsTheProgramsOwn(string source) => Assert.Empty(Of(source, "bad-form"));

    [Theory]
    [InlineData("(defn lazy-seq [x] x)\n(defn-async f [t] (lazy-seq (await t)))", 0)]
    [InlineData("(defn go [x] x)\n(defn f [t] (go (await t)))", 1)]
    [InlineData("(require \"m\" :refer (lazy-seq))\n(defn-async f [t] (lazy-seq (await t)))", 0)]
    public void AwaitIsCheckedByWhatTheNameAroundItMeans(string source, int warnings) =>
        Assert.Equal(warnings, Of(source, "bad-form").Count);

    [Fact]
    public void AnUnquoteWrittenWithLispSlashIsCode() =>
        Assert.Empty(Of("(defn f [unused] `(a (lisp/unquote unused)))", "unused-parameter"));

    [Fact]
    public void AnUnquoteWrittenWithLispSlashFindsItsName()
    {
        var text = "(def x 1)\n`(a (lisp/unquote x) (lisp/unquote-splicing x))";
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        var found = client.Request("textDocument/references", ReferencesTests.Params(new ReferencesTests.Marked("(def §^x 1)\n`(a (lisp/unquote x) (lisp/unquote-splicing x))"), true))["result"]!;
        Assert.Equal(3, found.AsArray().Count);
    }
}
