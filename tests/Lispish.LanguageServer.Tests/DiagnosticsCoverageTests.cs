using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>Diagnostics inside forms that used to be skipped whole: case, class-like forms, import, require, .NET names, macros.</summary>
public class DiagnosticsCoverageTests
{
    private const string Uri = "file:///a.lsp";

    private static List<JsonNode> Of(string text, string code)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return [.. client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Select(d => d!).Where(d => (string?)d["code"] == code)];
    }

    private static string Messages(List<JsonNode> found) => string.Join(", ", found.Select(f => (string?)f["message"]));

    // ---- case

    [Fact]
    public void ACaseResultIsCheckedForUndefinedNames()
    {
        var found = Assert.Single(Of("(define (f x) (case x 1 (nope x) 2 :two :other))", "undefined-symbol"));
        Assert.Contains("nope", (string?)found["message"]);
    }

    [Fact]
    public void ACaseDefaultAndTestedExpressionAreChecked()
    {
        Assert.Single(Of("(define (f x) (case (nope x) 1 :one 2))", "undefined-symbol"));
        Assert.Single(Of("(define (f x) (case x 1 :one (nope x)))", "undefined-symbol"));
    }

    [Fact]
    public void ACaseResultIsCheckedForArity()
    {
        Assert.Equal(2, Of("(define (g a b) a)\n(define (f x) (case x 1 (g 1) 2 (g 1 2) (g 1 2 3)))", "wrong-arity").Count);
    }

    [Theory]
    [InlineData("(define (f x) (case x 1 :one 2 :two :other))")]
    [InlineData("(define (f x) (case x (1 2 3) :small foo :symbol (bar baz) :either nil))")]
    [InlineData("(define (f x) (case x \"a\" 1 :kw 2 true 3 false 4 nil 5))")]
    [InlineData("(define (g a b) a)\n(define (f x) (case x (g 1) :quoted-list-is-data 2 (g 1 2)))")] // a constant list is data, not a call
    [InlineData("(define (f x) (case x 1))")]
    [InlineData("(define (f x) (case x))")]
    [InlineData("(define (f x) (let (y 2) (case x 1 y 2 (+ y 1))))")]
    public void ValidCaseFormsAreNotFlagged(string text)
    {
        Assert.Empty(Of(text, "undefined-symbol"));
        Assert.Empty(Of(text, "wrong-arity"));
    }

    // ---- import

    [Fact]
    public void NamesAreStillCheckedInAFileThatImports()
    {
        var found = Assert.Single(Of("(import System.Text)\n(define (f) (nope 1))", "undefined-symbol"));
        Assert.Contains("nope", (string?)found["message"]);
    }

    [Theory]
    [InlineData("(import System.Text.StringBuilder :as builder)\n(define (f) (new builder))")]
    [InlineData("(import (System.Text StringBuilder))\n(define (f) (new StringBuilder))")]
    [InlineData("(import (System.Collections.Generic list))\n(define (f) (new list))")]
    [InlineData("(import System.Linq)\n(define (f xs) (.ToList xs))")]
    [InlineData("(define (f) (import System.Text.StringBuilder :as inner) (new inner))")]
    public void NamesThatImportBringsInAreKnown(string text) => Assert.Empty(Of(text, "undefined-symbol"));

    // ---- require that cannot be found

    [Fact]
    public void AnUnfoundRequireWithAnAliasOrReferListStillLetsOtherNamesBeChecked()
    {
        var found = Assert.Single(Of("(require nowhere :as n :refer (a b))\n(a 1)\n(b 2)\n(n/c 3)\n(nope 4)", "undefined-symbol"));
        Assert.Contains("nope", (string?)found["message"]);
    }

    [Fact]
    public void AnUnfoundPlainRequireStaysSilentBecauseItBringsInUnknownNames() =>
        Assert.Empty(Of("(require nowhere)\n(anything 1)", "undefined-symbol"));

    // ---- names a host adds

    [Fact]
    public void NamesOfTheWebHostAreKnownAndItsMacrosAreNotLookedInto()
    {
        var text = "(service Store)\n(defendpoints Api (get \"/a\" ((q string)) string (ok q)))\n(configure-services (lambda (s) s))\n(serve :urls \"x\")";
        Assert.Empty(Of(text, "undefined-symbol"));
        Assert.Empty(Of(text, "wrong-arity"));
    }

    [Fact]
    public void EveryTopLevelNameOfWebLspIsKnown()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Lispish.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var names = System.Text.RegularExpressions.Regex.Matches(
                File.ReadAllText(Path.Combine(root!, "src/Lispish.Web/web.lsp")) + File.ReadAllText(Path.Combine(root!, "src/Lispish.Web/LispishWeb.cs")),
                @"^\((?:define|defmacro) \(?([^\s()]+)|evaluator\.Define\(""([^""]+)""", System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();
        Assert.True(names.Count > 10);
        foreach (var name in names)
            Assert.Empty(Of($"(define (caller) ({name}))", "undefined-symbol"));
    }

    // ---- protocols, generic functions, exceptions, interfaces

    private const string Shapes = "(defrecord sq (s))\n(defprotocol shape (area (x)) (scale (x f)))\n";

    [Fact]
    public void ProtocolFunctionsAreKnownAndExtendBodiesAreChecked()
    {
        var text = Shapes + "(extend sq shape (area (x) (sq-s x)) (scale (x f) (nope x f)))\n(area (sq 1))";
        var found = Assert.Single(Of(text, "undefined-symbol"));
        Assert.Contains("nope", (string?)found["message"]);
    }

    [Fact]
    public void ProtocolFunctionsAreCheckedForArity()
    {
        Assert.Single(Of(Shapes + "(area 1 2)", "wrong-arity"));
        Assert.Empty(Of(Shapes + "(area 1)\n(scale 1 2)", "wrong-arity"));
    }

    [Fact]
    public void ExtendClausesAreNotTakenForCalls()
    {
        var text = Shapes + "(extend sq shape (area (x) (sq-s x)) (scale (x f) (sq (* f (sq-s x)))))";
        Assert.Empty(Of(text, "wrong-arity"));
        Assert.Empty(Of(text, "undefined-symbol"));
    }

    [Fact]
    public void DefmethodBodiesAreChecked()
    {
        var text = "(defgeneric f (x))\n(defmethod f ((x int)) (nope x))\n(defmethod f (x) x)\n(defmethod f ((x nil)) 0)";
        var found = Assert.Single(Of(text, "undefined-symbol"));
        Assert.Contains("nope", (string?)found["message"]);
    }

    [Theory]
    [InlineData("(defexception MyErr :base System.ArgumentException (code))\n(define (f) (throw (new MyErr \"x\" 1)))")]
    [InlineData("(defexception my-err (code (detail string)))\n(define (f) (throw (new my-err 1 \"d\")))")]
    [InlineData("(defrecord point (x y))\n(define (f p) (point-x p))")]
    [InlineData("(definterface IShape (:extends System.IDisposable) (Area (this) double) (property Name string get set) (property Kind string (get (this) \"shape\")) (event Changed System.EventHandler) (static Origin () int 0) (Describe (this) string \"a shape\"))")]
    [InlineData("(definterface IBox<T> (Scale<U> (this (by U)) T) (Put (this (value T)) void (println value)))")]
    public void ValidExceptionRecordAndInterfaceFormsAreNotFlagged(string text)
    {
        Assert.Empty(Of(text, "undefined-symbol"));
        Assert.Empty(Of(text, "wrong-arity"));
    }

    [Fact]
    public void AnInterfaceDefaultBodyIsChecked()
    {
        var found = Assert.Single(Of("(definterface IShape (Area (this) double) (Describe (this) string (nope this)))", "undefined-symbol"));
        Assert.Contains("nope", (string?)found["message"]);
    }

    // ---- defclass and reify

    [Theory]
    [InlineData("(defclass Person (event Renamed System.EventHandler) (property Name string) (method Rename (this (name string)) void (set! (.Name this) name) (raise-event this Renamed this System.EventArgs:Empty)))")]
    [InlineData("(defclass person (event renamed System.EventHandler) (method rename (this) void (raise-event this renamed this nil)))")]
    [InlineData("(defclass Job (:attributes (Obsolete \"use Task instead\")) (property Title string))")]
    [InlineData("(defclass Greeter (method Greet (this (name string)) System.Threading.Tasks.Task<string> (await (Task:FromResult name))))")]
    [InlineData("(defclass Counter (property Count int get set) (constructor (this (start int)) (set! (.Count this) start)) (static Make ((n int)) Counter (new Counter n)) (method Bump (this) void (set! (.Count this) (+ (.Count this) 1))))")]
    [InlineData("(defclass Cmp (:implements System.Collections.Generic.IComparer<string> (Compare (this a b) (- (.Length a) (.Length b)))))")]
    [InlineData("(defclass Item (:implements System.IDisposable (Dispose (this) nil)) (property Id int (get (this) 1) (set (this value) value)))")]
    [InlineData("(defclass Wrapped (:extends System.Exception (property Extra string)) (constructor (this (m string)) (:base m)))")]
    [InlineData("(defclass Box (property Value object) (method Show (this (x int) (y (:attributes (Obsolete)))) void (println x y this)))")]
    [InlineData("(define total 3)\n(define o (reify (:implements System.Collections.Generic.IComparer<string> (Compare (this a b) (+ total (.Length a))))))")]
    [InlineData("(define o (reify (:extends System.Object (:args)) (method ToString (this) string \"x\")))")]
    [InlineData("(define o (reify (:implements System.IDisposable (dispose (this) nil))))")]
    [InlineData("(defclass Base2 (method Hello (this) string \"hi\"))\n(defclass Derived (:extends Base2 (method Hello (this) string (str (base .Hello this) \"!\"))))")]
    public void ValidClassAndReifyFormsAreNotFlagged(string text)
    {
        var found = Of(text, "undefined-symbol");
        Assert.True(found.Count == 0, Messages(found));
        found = Of(text, "wrong-arity");
        Assert.True(found.Count == 0, Messages(found));
    }

    [Theory]
    [InlineData("(defclass A (method M (this) void (nope this)))")]
    [InlineData("(defclass A (constructor (this) (nope)))")]
    [InlineData("(defclass A (static S () int (nope)))")]
    [InlineData("(defclass A (property P int (get (this) (nope))))")]
    [InlineData("(defclass A (:implements System.IDisposable (Dispose (this) (nope))))")]
    [InlineData("(define o (reify (:implements System.IDisposable (Dispose (this) (nope)))))")]
    [InlineData("(define o (reify (:extends System.Object (:args (nope)))))")]
    public void UndefinedNamesInMemberBodiesAreFlagged(string text)
    {
        var found = Assert.Single(Of(text, "undefined-symbol"));
        Assert.Contains("nope", (string?)found["message"]);
    }

    [Fact]
    public void ACallInAMethodBodyIsCheckedForArity()
    {
        Assert.Single(Of("(define (g a b) a)\n(defclass A (method M (this) void (g 1)))", "wrong-arity"));
        Assert.Empty(Of("(define (g a b) a)\n(defclass A (method M (this) void (g 1 2)))", "wrong-arity"));
    }

    [Fact]
    public void AMemberNamedLikeAFunctionIsNotTakenForACall()
    {
        // method, static, property and get are member kinds, not calls of a function of that name.
        var text = "(define (get a b c) a)\n(define (method a) a)\n(defclass A (property P int (get (this) 1)) (method M (this) void 1) (static S () int 1))";
        Assert.Empty(Of(text, "wrong-arity"));
    }
}
