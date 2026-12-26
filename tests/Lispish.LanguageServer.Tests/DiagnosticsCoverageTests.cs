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

    [Theory]
    [InlineData("(define (square x) x)\n(println [square 1 2])")]
    [InlineData("(println [first 1 2])")]
    public void TheFirstItemOfAVectorIsNotCalled(string text) => Assert.Empty(Of(text, "wrong-arity"));

    [Theory]
    [InlineData("(println [(if)])")]
    [InlineData("(println {:a (if)})")]
    [InlineData("(println {(if) 1})")]
    [InlineData("(println #{(if)})")]
    public void TheItemsOfALiteralAreChecked(string text) => Assert.Single(Of(text, "bad-form"));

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

    // A vector is one argument, and in what a data frame's verb is given, count is the verb's own.
    [Theory]
    [InlineData("(define (f x) x)\n(f #(1 2))")]
    [InlineData("(require lispish.frames :as f)\n(define t (f/rows #(:a) #(#(1))))\n(f/frame? #(1))")]
    [InlineData("(require lispish.frames :as f)\n(define (g t) (f/agg t :n (count)))")]
    [InlineData("(require lispish.frames :refer (agg))\n(define (g t) (-> t (agg :n (count))))")]
    public void AnArgumentIsCountedAsItIsRead(string text) => Assert.Empty(Of(text, "wrong-arity"));

    [Theory]
    [InlineData("(define (g a &optional b) a)\n(g 1)\n(g 1 2)")]
    [InlineData("(define (g a &optional (b 2)) a)\n(g 1)")]
    [InlineData("(defmacro m (a &optional b) a)\n(m 1)")]
    [InlineData("(define (g a &key b) a)\n(g 1)\n(g 1 :b 2)")]
    public void WhatMayBeLeftOutIsNotAskedFor(string text) => Assert.Empty(Of(text, "wrong-arity"));

    [Theory]
    [InlineData("(define (g a &optional b) a)\n(g)", "The function g takes 1 to 2 arguments but is given 0")]
    [InlineData("(define (g a &optional b) a)\n(g 1 2 3)", "The function g takes 1 to 2 arguments but is given 3")]
    [InlineData("(define (g a &key b) a)\n(g)", "The function g takes at least 1 argument but is given 0")]
    [InlineData("(define-async (g a) a)\n(define-async (f) (await (g)))", "The function g takes 1 argument but is given 0")]
    public void ACountOutsideWhatIsTakenIsReported(string text, string message) =>
        Assert.Equal(message, (string?)Assert.Single(Of(text, "wrong-arity"))["message"]);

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

    [Theory]
    [InlineData("(define (f) (ok 1))\n(text \"x\")\n(status 200)")]
    public void WebHostNamesAreNotKnownInAFileThatDoesNotUseTheHost(string text)
    {
        Assert.Equal(3, Of(text, "undefined-symbol").Count);
    }

    [Theory]
    [InlineData("(require web)\n(define (f) (ok 1))")]
    [InlineData("(load \"web.lsp\")\n(define (f) (ok 1))")]
    [InlineData("(defendpoints Api)\n(define (f) (ok 1))")]
    public void WebHostNamesAreKnownInAFileThatUsesTheHost(string text)
    {
        using var ws = new TempWorkspace(("web.lsp", "(define (zzz) 1)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("main.lsp"), text);
        var found = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (string?)d!["code"] == "undefined-symbol");
        Assert.Empty(found);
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

    // ---- .NET names

    [Theory]
    [InlineData("(System.Mathh:Abs -1)", "unknown-type", "System.Mathh")]
    [InlineData("(define x System.Mathh:PI)", "unknown-type", "System.Mathh")]
    [InlineData("(new System.Text.StringBuilderr)", "unknown-type", "System.Text.StringBuilderr")]
    [InlineData("(cast System.Int33 1)", "unknown-type", "System.Int33")]
    [InlineData("(try (f) (catch System.Exceptionn e e))", "unknown-type", "System.Exceptionn")]
    [InlineData("(System.Math:Abss -1)", "unknown-member", "Abss")]
    [InlineData("(define x System.Math:PIE)", "unknown-member", "PIE")]
    [InlineData("(System.Console:WriteLin \"x\")", "unknown-member", "WriteLin")]
    [InlineData("(defclass C (static S () int 1))\n(C:Nope)", "unknown-member", "Nope")]
    [InlineData("(defclass C (property P int) (method M (this) void 1))\n(C:M)", "unknown-member", "M")]
    public void ADotNetNameThatCannotResolveIsAWarning(string text, string code, string mentioned)
    {
        var found = Assert.Single(Of(text, code));
        Assert.Equal(2, (int?)found["severity"]);
        Assert.Contains(mentioned, (string?)found["message"]);
    }

    [Theory]
    [InlineData("(System.Math:Abs -1)")]
    [InlineData("(define x System.Math:PI)")]
    [InlineData("(System.Console:WriteLine \"x\")")]
    [InlineData("(System.Enum:TryParse<System.DayOfWeek> \"Monday\")")]
    [InlineData("(define d System.DayOfWeek:Monday)")]
    [InlineData("(System.Linq.Enumerable:Count (list 1 2))")]
    [InlineData("(System.Environment:GetEnvironmentVariable \"A\")")]
    [InlineData("(System.Threading.Tasks.Task:Delay 1)")]
    [InlineData("(define f System.Environment.SpecialFolder:Desktop)")]
    [InlineData("(new System.Collections.Generic.List<int>)")]
    [InlineData("(new System.Text.StringBuilder)")]
    [InlineData("(defclass A (static Run ((x int)) int (:attributes (System.ComponentModel.Description \"m\")) x))")] // Attribute may be left off
    [InlineData("(Math:Abs -1)")] // a short name might be an alias that a host defines
    [InlineData("(Foo.Bar:Baz)")]
    [InlineData("(Microsoft.AspNetCore.Http.Results:Ok)")]
    [InlineData("'(System.Mathh:Abs 1)")]
    [InlineData("(import System.Text)\n(.ToList (list 1))")]
    [InlineData("(defclass System.Widgets.Thing (static S () int 1))\n(System.Widgets.Thing:S)")]
    [InlineData("(defclass C (static S () int 1))\n(C:S)\n(C:Equals 1 2)\n(C:ReferenceEquals 1 2)")]
    [InlineData("(defclass C (:extends System.Exception (static S () int 1)))\n(C:Anything)")]
    public void ADotNetNameThatResolvesOrCannotBeJudgedIsNotFlagged(string text)
    {
        Assert.Empty(Of(text, "unknown-type"));
        Assert.Empty(Of(text, "unknown-member"));
    }

    // ---- macros

    private const string Unless = "(defmacro my-unless (c & body) `(if ,c nil (do ,@body)))\n";
    private const string LetOne = "(defmacro my-let1 (n v & body) `(let (,n ,v) ,@body))\n";

    [Fact]
    public void WhatIsInsideAKnownMacrosArgumentsIsChecked()
    {
        var found = Assert.Single(Of(Unless + "(define (f x) (my-unless x (nope x)))", "undefined-symbol"));
        Assert.Contains("nope", (string?)found["message"]);
        Assert.Equal(1, (int?)found["range"]!["start"]!["line"]);
        Assert.Equal(28, (int?)found["range"]!["start"]!["character"]);
    }

    [Fact]
    public void AMacroThatBindsANameLetsItsBodySeeIt()
    {
        Assert.Empty(Of(LetOne + "(define (f) (my-let1 q 1 (+ q 1)))", "undefined-symbol"));
        var found = Assert.Single(Of(LetOne + "(define (f) (my-let1 q 1 (+ q zz)))", "undefined-symbol"));
        Assert.Contains("zz", (string?)found["message"]);
        // Outside the macro the name is not bound.
        found = Assert.Single(Of(LetOne + "(define (f) (my-let1 q 1 q) q)", "undefined-symbol"));
        Assert.Contains("'q'", (string?)found["message"]);
    }

    [Fact]
    public void ACallInsideAMacroArgumentIsCheckedForArity()
    {
        var found = Assert.Single(Of("(define (g a b) a)\n" + Unless + "(define (f x) (my-unless x (g 1)))", "wrong-arity"));
        Assert.Contains("function g", (string?)found["message"]);
    }

    [Fact]
    public void AMacroThatDefinesANameMakesItKnown()
    {
        var define = "(defmacro defconst (n v) `(define ,n ,v))\n(defconst answer 42)\n";
        Assert.Empty(Of(define + "(define (f) answer)", "undefined-symbol"));
        Assert.Single(Of(define + "(define (f) (nope))", "undefined-symbol"));
    }

    [Fact]
    public void MacrosThatExpandToMacrosAreFollowed()
    {
        var text = "(defmacro a (x) `(b ,x))\n(defmacro b (x) `(do ,x))\n(define (f) (a (nope)))";
        Assert.Single(Of(text, "undefined-symbol"));
    }

    [Fact]
    public void AnArgumentUsedTwiceIsReportedOnce() =>
        Assert.Single(Of("(defmacro twice (x) `(do ,x ,x))\n(define (f) (twice (nope)))", "undefined-symbol"));

    [Theory]
    [InlineData("(defmacro m (x) (list 'do x))\n(define (f) (m (nope)))")] // computed: cannot be followed
    [InlineData("(defmacro mk (n) (list 'define n 1))\n(mk foo)\n(define (f) (foo))")] // may define any name
    [InlineData("(defmacro qq (x) `(list '(a b) ,x))\n(define (f) (qq (+ 1 2)))")] // quote in the template
    [InlineData("(defmacro bad (x) `(nope ,x))\n(define (f) (bad 1))")] // the template's own fault
    [InlineData("(defmacro ev (x) `(eval ,(list x)))\n(define (f) (ev (nope)))")] // computed unquote
    [InlineData("(defmacro nested (x) `(list `(a ,x) ,x))\n(define (f) (nested 1))")]
    [InlineData("(defmacro my-unless (c & body) `(if ,c nil (do ,@body)))\n(define (f x) (my-unless x 'foo))")] // a quoted argument
    [InlineData("(defmacro two (a b) `(list ,a ,b))\n(define (f) (two 1))")] // wrong arity is the call's own error
    [InlineData("(defmacro m1 (x) \"doc\" `(list ,x))\n(define (f) (m1 (nope)))")]
    public void MacrosThatCannotBeAnalysedStaySilent(string text) => Assert.Empty(Of(text, "undefined-symbol"));

    [Fact]
    public void ANamedMacroDefinedTwiceIsNotFollowed()
    {
        var text = "(defmacro m (x) `(list ,x))\n(defmacro m (x) `(do ,x))\n(define (f) (m (nope)))";
        Assert.Empty(Of(text, "undefined-symbol"));
    }

    [Fact]
    public void AMacroFromAnotherFileIsFollowed()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export my-unless))\n(defmacro my-unless (c & body) `(if ,c nil (do ,@body)))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("main.lsp"), "(require lib :refer (my-unless))\n(define (f x) (my-unless x (nope x)))");
        var found = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
            .Where(d => (string?)d!["code"] == "undefined-symbol").ToList();
        Assert.Single(found);
        Assert.Contains("nope", (string?)found[0]!["message"]);
    }
}
