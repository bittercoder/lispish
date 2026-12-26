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
    [InlineData("(define (and a b) (list a b))\n(and 1 2)")]
    [InlineData("(define cond 1)\ncond")]
    [InlineData("(defmacro or (x) x)\n(or 1)")]
    [InlineData("(define (f new) (new 1))\n(f (lambda (x) x))")]
    [InlineData("(let (let (lambda (x) x)) (let 2))")]
    public void ADefinitionThatHidesAFormIsAWarning(string source)
    {
        var found = Assert.Single(Of(source));
        Assert.Equal(2, (int?)found["severity"]);
        Assert.Contains("hides the built-in form", (string?)found["message"]);
    }

    [Theory]
    [InlineData("(define (f new types) (list new types))\n(f 1 2)")]
    [InlineData("(define (map f xs) (list f xs))\n(map 1 2)")]
    [InlineData("(and 1 2)\n(lisp/and 1 2)\n(lisp/map inc (list 1))")]
    public void NothingElseIs(string source)
    {
        Assert.Empty(Of(source));
        Assert.Empty(Of(source, "undefined-symbol"));
    }

    [Theory]
    [InlineData("(define if 1)")]
    [InlineData("(define (f do) do)\n(f 1)")]
    [InlineData("(define lisp/map 1)")]
    [InlineData("(let (try 1) try)")]
    public void AReservedNameIsReportedOnce(string source) => Assert.Single(Of(source, "bad-form"));

    // The program's own function is called, so nothing is said of how the form is written.
    [Theory]
    [InlineData("(define (let x) x)\n(let 1)")]
    [InlineData("(define (cond x) x)\n(cond true)")]
    public void AHiddenFormIsNotCheckedAsOne(string source) => Assert.Empty(Of(source, "bad-form"));

    [Theory]
    [InlineData("(lisp/let (a 1) a)")]
    [InlineData("(lisp/let (a 1) (+ a 1))\n")]
    [InlineData("(lisp/define (f x) x)\n(f 1)")]
    [InlineData("(lisp/define v (lisp/lambda (x) x))\n(v 1)")]
    [InlineData("(lisp/import System.Text.StringBuilder :as SB)\n(new SB)")]
    public void LispSlashBindsAsTheFormDoes(string source) => Assert.Empty(Of(source, "undefined-symbol"));

    [Fact]
    public void ANameBoundByAHiddenFormIsNotBound() =>
        Assert.NotEmpty(Of("(define (let x y) y)\n(let (a 1) a)", "undefined-symbol"));

    [Theory]
    [InlineData("(require \"m\" :refer (let))\n(let 1)")]
    [InlineData("(require \"m\" :refer (first) :rename ((first cond)))\n(cond true)")]
    [InlineData("(do (require \"m\" :refer (let)))\n(let 1)")]
    public void AReferredNameIsTheProgramsOwn(string source) => Assert.Empty(Of(source, "bad-form"));

    [Theory]
    [InlineData("(define (lazy-seq x) x)\n(define-async (f t) (lazy-seq (await t)))", 0)]
    [InlineData("(define (go x) x)\n(define (f t) (go (await t)))", 1)]
    [InlineData("(require \"m\" :refer (lazy-seq))\n(define-async (f t) (lazy-seq (await t)))", 0)]
    public void AwaitIsCheckedByWhatTheNameAroundItMeans(string source, int warnings) =>
        Assert.Equal(warnings, Of(source, "bad-form").Count);

    [Fact]
    public void AnUnquoteWrittenWithLispSlashIsCode() =>
        Assert.Empty(Of("(define (f unused) `(a (lisp/unquote unused)))", "unused-parameter"));

    [Fact]
    public void AnUnquoteWrittenWithLispSlashFindsItsName()
    {
        var text = "(define x 1)\n`(a (lisp/unquote x) (lisp/unquote-splicing x))";
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        var found = client.Request("textDocument/references", ReferencesTests.Params(new ReferencesTests.Marked("(define §^x 1)\n`(a (lisp/unquote x) (lisp/unquote-splicing x))"), true))["result"]!;
        Assert.Equal(3, found.AsArray().Count);
    }
}
