using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class AnalysisDiagnosticsTests
{
    private const string Uri = "file:///a.lsp";

    private static List<JsonNode> Of(string text, string code)
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return Select(client.Notification("textDocument/publishDiagnostics"), code);
    }

    private static List<JsonNode> Select(JsonNode published, string code) =>
        [.. published["diagnostics"]!.AsArray().Select(d => d!).Where(d => (string?)d["code"] == code)];

    // ---- undefined symbols

    [Fact]
    public void AnUndefinedNameIsAWarningOnTheName()
    {
        var found = Assert.Single(Of("(define x 1)\n(foo-bar 1)", "undefined-symbol"));
        Assert.Equal(2, (int?)found["severity"]);
        Assert.Contains("foo-bar", (string?)found["message"]);
        Assert.Equal(1, (int?)found["range"]!["start"]!["line"]);
        Assert.Equal(1, (int?)found["range"]!["start"]!["character"]);
        Assert.Equal(8, (int?)found["range"]!["end"]!["character"]);
    }

    [Theory]
    [InlineData("(map inc (list 1 2))")]
    [InlineData("(if true 1 2)")]
    [InlineData("(define (f x) (g x))\n(define (g x) x)")]
    [InlineData("(define x '(a b c))\n(define y (quote (d e)))")]
    [InlineData("(Math:Abs -1)")]
    [InlineData("(Console:WriteLine \"x\")")]
    [InlineData("(System.Math:Abs -1)")]
    [InlineData("(let (x 1 y 2) (+ x y))")]
    [InlineData("(defmacro swap (a b) `(list ,b ,a))\n(swap 1 2)")]
    [InlineData("(defmacro my-let1 (n v & body) `(let (,n ,v) ,@body))\n(my-let1 q 1 (+ q 1))")]
    [InlineData("(defrecord point (x y))\n(define p (make-point 1 2))\n(point-x p)\n(point? p)")]
    [InlineData("(defunion shape (circle r) (rect w h))\n(define c (circle 1))\n(circle-r c)\n(rect? c)\n(shape? c)")]
    [InlineData("(defunion shape (circle r) (rect w h))\n(match (circle 1) (circle r) r (rect w h) w)")]
    [InlineData("(defunion IntOrText long string)\n(match (new IntOrText 1) (long n) n (string s) 0)")]
    [InlineData("(defunion shape (circle r) (rect w h))\n(defunion box (boxed v) (none))\n(match (boxed (circle 1)) (boxed (circle r)) :when (> r 0) r (boxed _) 0 (none) 0)")]
    [InlineData("(match 1 (or (long n) (double n)) :when (> n 0) n :else 0)")]
    [InlineData("(match \"a\" (string s :Length n) n :else 0)")]
    [InlineData("(defrecord point (x y))\n(match (point 1 2) (point a b) (+ a b))")]
    [InlineData("(match (list 1 2 3) (list a & more) (cons a more) (list) 0)")]
    [InlineData("(match (mutable-dict (\"a\" 1)) (dict \"a\" v) v :else 0)")]
    [InlineData("(define limit 3)\n(match 3 (== limit) 1 (? even? n) n (? (lambda (q) (> q 1))) 2 (number n) n :else 0)")]
    [InlineData("(match 3 (and (integer n) (not 4)) n (app inc m) m 'a 1 :else 0)")]
    [InlineData("(defpattern positive (p) `(and (number ,p) (? (lambda (x#) (> x# 0)))))\n(match 3 (positive n) n :else 0)")]
    [InlineData("(defunion Num :struct long string (:members (method Twice (this (by long)) long (* by 2)) (static Of ((n long)) Num (new Num n))))\n(.Twice (new Num 1) 2)")]
    [InlineData("(defclass Shape (:closed))\n(defclass Circle (:extends Shape))\n(match (new Circle) (Circle c) 1)")]
    [InlineData("(define (f) (define (g) 1) (g))")]
    [InlineData("(try (raise-error \"x\") (catch Exception e (str e)))")]
    [InlineData("(doseq (i (list 1 2)) (println i))")]
    [InlineData("(define-async (f) (await (Task:Delay 1)))")]
    [InlineData("(defclass counter (property count int) (method bump (this) void (set! (.count this) (+ (.count this) 1))))")]
    [InlineData("(cond (= 1 2) 3 :else 4)")]
    public void KnownNamesAreNotFlagged(string text)
    {
        var found = Of(text, "undefined-symbol");
        Assert.True(found.Count == 0, string.Join(", ", found.Select(f => (string?)f["message"])));
    }

    // A type that a macro's expansion defines inside a function is not one that a tool can know of without running the
    // code, so nothing is said of the names used for it, while a name that is nothing is still flagged.
    [Fact]
    public void ATypeThatAMacroDefinesAndUsesInAFunctionIsNotFlagged()
    {
        var found = Of("(defmacro m () `(do (import System.Text.StringBuilder :as builder) (defclass ,'thing) "
            + "(list (new builder) (typeof builder) (cast builder nil) (as thing 1) (new thing))))\n"
            + "(define (f) (m))\n(f)\n(nope-here 1)", "undefined-symbol");
        Assert.Contains("nope-here", (string?)Assert.Single(found)["message"]);
    }

    [Fact]
    public void AnUnknownSystemTypeIsStillFlaggedBesideAliasesThatAMacroDefines()
    {
        var found = Of("(defmacro m () `(do (import System.Text.StringBuilder :as builder) (new builder)))\n"
            + "(define (f) (m))\n(new System.Nope)", "unknown-type");
        Assert.Contains("System.Nope", (string?)Assert.Single(found)["message"]);
    }

    [Fact]
    public void NamesImportedByReferAndAliasAreKnown()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export twice thrice))\n(define (twice x) (* 2 x))\n(define (thrice x) (* 3 x))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open("file:///main.lsp", "(require lib :refer (twice) :as l)\n(twice 1)\n(l/thrice 2)\n(l/missing 3)");
        var found = Select(client.Notification("textDocument/publishDiagnostics"), "undefined-symbol");
        Assert.DoesNotContain(found, d => ((string?)d["message"])!.Contains("twice") || ((string?)d["message"])!.Contains("thrice"));
    }

    [Fact]
    public void ANameExportedWithoutADefinitionIsNotTakenForAMacro()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export ghost))\n(define (other) 1)"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open("file:///main.lsp", "(require lib :refer (ghost))\n(ghost 1)\n(nope-here 2)");
        var found = Select(client.Notification("textDocument/publishDiagnostics"), "undefined-symbol");
        Assert.Contains(found, d => ((string?)d["message"])!.Contains("nope-here"));
    }

    [Fact]
    public void AFileWithNoMacroInTheWorkspaceDoesNoExpansionWork()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(define (f x) (+ x 1))\n(f 1)\n(nope 2)");
        var found = Select(client.Notification("textDocument/publishDiagnostics"), "undefined-symbol");
        Assert.Single(found);
        Assert.Equal(0, client.Server.ExpansionRuns);
    }

    [Fact]
    public void AFileWithAMacroDoesExpansionWork()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(defmacro swap (a b) `(list ,b ,a))\n(swap 1 2)");
        client.Notification("textDocument/publishDiagnostics");
        Assert.True(client.Server.ExpansionRuns > 0);
    }

    [Fact]
    public void AnUnresolvableRequireTurnsTheCheckOff()
    {
        Assert.Empty(Of("(require nowhere)\n(something-from-nowhere 1)", "undefined-symbol"));
    }

    // A form with a body must not hide it: each of these has one name, nope, that nothing defines.
    [Theory]
    [InlineData("(defendpoints E (get \"/a\" () string (nope 1)))")]
    [InlineData("(defendpoints E (:prefix \"/p\") (post \"/a/{id}\" ((id int)) (:attributes (Authorize)) (nope id)))")]
    [InlineData("(service System.Object :scoped (lambda (provider) (nope provider)))")]
    [InlineData("(go (nope 1))")]
    [InlineData("(define (f) (while true (nope)))")]
    [InlineData("(define (f c) (<! (nope c)))")]
    [InlineData("(define (f c) (>! c (nope 1)))")]
    [InlineData("(define-async (f) (delay-async (nope)))")]
    [InlineData("(define (f c) (doseq-chan (x c) (nope x)))")]
    [InlineData("(define (f c) (select ((<! c) x (nope x))))")]
    [InlineData("(define (f c) (select :priority ((>! c 1) (sent ch) (list sent ch)) (:default (nope))))")]
    [InlineData("(define (f c) (select ((nope c) x x)))")]
    [InlineData("(define-async (f) (receive (list :a x) (nope x)))")]
    [InlineData("(define-async (f) (receive x :when (nope x) x (after 10 1)))")]
    [InlineData("(define-async (f) (receive x x (after 10 (nope))))")]
    [InlineData("(defserver s (init (n) (nope n)))")]
    [InlineData("(defserver s (init () 1) (call (list :a k) state (reply (nope k) state)))")]
    [InlineData("(defserver s (init () 1) (tell k state :when (nope k) (noreply state)))")]
    [InlineData("(defserver s (init () 1) (info k state (noreply (nope k state))))")]
    [InlineData("(defserver s (init () 1) (terminate reason state (nope reason state)))")]
    [InlineData("(define (f v) (match v (list a b) (nope a b) :else 0))")]
    [InlineData("(define (f v) (match v x :when (nope x) x :else 0))")]
    [InlineData("(defpattern positive (n) (list '? (nope) n))")]
    [InlineData("(define (f x) (check-arg x (nope x) \"a number\"))")]
    [InlineData("(flow work (a (flow/source (nope))))")]
    [InlineData("(flow work \"doc\" (a (flow/source (list 1))) (b \"doc\" (flow/map (lambda (x) (nope x))) :in a))")]
    [InlineData("(pipeline work (list 1) (ch/map (lambda (x) (nope x))))")]
    [InlineData("(defstage twice :kind :stage :op :twice :run (lambda (x) (nope x)))")]
    [InlineData("(require lispish.testing :refer (deftest is))\n(deftest \"a\" (is (= 1 (nope))))")]
    [InlineData("(require lispish.testing :refer (deftest is throws?))\n(deftest \"a\" (is (throws? (nope))))")]
    [InlineData("(flow work (defaults :buffer (nope)) (a (flow/source (list 1))))")]
    [InlineData("(flow work (a (flow/source (list 1))) (on-error a :retry (nope)))")]
    [InlineData("(defstage s :kind (nope) :op :s)")]
    [InlineData("(defstage s :kind :stage :op (nope))")]
    [InlineData("(defstage s :kind :stage :op :s :output (nope))")]
    [InlineData("(defstage s :kind :stage :op :s :doc (nope))")]
    [InlineData("(pipeline work nope (ch/map inc))")]
    [InlineData("(flow work (pipeline nope (ch/map inc)))")]
    [InlineData("(define (f) (match (nope) :else 0))")]
    [InlineData("(define-async (f) (receive x (nope x)))")]
    public void AnUndefinedNameInTheBodyOfAFormIsAWarning(string text)
    {
        var found = Assert.Single(Of(text, "undefined-symbol"));
        Assert.Contains("'nope'", (string?)found["message"]);
    }

    // What running a using would refuse of how it is written is reported without running it, once.
    [Theory]
    [InlineData("(using x 1)", "this is not a list of names and values")]
    [InlineData("(define (f) (using x 1))", "this is not a list of names and values")]
    [InlineData("(define (f) (using) 1)", "using needs a list of names and values")]
    [InlineData("(define (f) (using (a) 1))", "using: a has no value")]
    [InlineData("(define (f) (using (1 2) 3))", "using: expected a name to bind, got 1")]
    public void AUsingThatIsWrittenWronglyIsReported(string text, string message)
    {
        var found = Assert.Single(Of(text, "bad-form").Concat(Of(text, "undefined-symbol")));
        Assert.StartsWith(message, (string?)found["message"]);
    }

    // The words and names that those forms are written with are not reported, as calls or otherwise.
    [Theory]
    [InlineData("(define (get a) a)\n(defendpoints E (get \"/a\" () string (ok \"x\")) (delete \"/a/{id}\" ((id int)) (no-content)))")]
    [InlineData("(define (call a) a)\n(define (init) 1)\n(defserver s (init () 1) (call :n state (reply 1 state)) (tell :x state (noreply state)))")]
    [InlineData("(defserver s (init () 1))\n(define-async (f) (await (call (spawn s) :n)))")]
    [InlineData("(define-async (f c) (select ((<! c) (value ch) (list value ch)) ((>! c 1) sent sent) (:default nil)))")]
    [InlineData("(define-async (f) (receive (list :a x) x (after 10 :no)))")]
    [InlineData("(define (f v) (match v (and x (? number?)) x (or 1 2) 2 (not nil) 3 _ 4))")]
    [InlineData("(defpattern positive (n) (list 'and (list '? 'pos?) n))\n(define (f v) (match v (positive n) n :else 0))")]
    [InlineData("(flow work (defaults :buffer 2) (a (flow/source (list 1))) (b (flow/map inc) :in a) (on-error b :retry 2))")]
    [InlineData("(flow work (defaults :dead-letter errors) (a (flow/source (list 1))) (errors (flow/sink print) :in a))")]
    [InlineData("(define items (list 1))\n(flow work (pipeline :in a (ch/map inc)) (a (flow/source items)))")]
    public void TheWordsOfAFormWithABodyAreNotUndefined(string text)
    {
        Assert.Empty(Of(text, "undefined-symbol"));
        Assert.Empty(Of(text, "wrong-arity"));
    }

    [Fact]
    public void TheRepositorysOwnSourcesHaveNoFalsePositives()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Lispish.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var files = Directory.GetFiles(Path.Combine(root!, "src/Lispish/lib/core"), "*.lsp")
            .Select(f => Path.GetRelativePath(root!, f).Replace('\\', '/'))
            .Concat(new[] { "src/Lispish.Web/web.lsp", "examples/todo-api/todo.lsp", "examples/unions/unions.lsp" }).ToArray();
        foreach (var file in files)
        {
            using var client = new TestClient();
            client.Initialize();
            client.Open("file:///" + file, File.ReadAllText(Path.Combine(root!, file)));
            var found = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray()
                .Where(d => (int?)d!["severity"] == 2).ToList();
            Assert.True(found.Count == 0, file + ": " + string.Join(", ", found.Select(f => (string?)f!["message"])));
        }
    }

    // ---- arity

    [Fact]
    public void TooFewArgumentsToAKnownFunctionIsAWarning()
    {
        var found = Assert.Single(Of("(define (add a b) (+ a b))\n(add 1)", "wrong-arity"));
        Assert.Equal(2, (int?)found["severity"]);
        Assert.Contains("add", (string?)found["message"]);
        Assert.Contains("2", (string?)found["message"]);
        Assert.Equal(1, (int?)found["range"]!["start"]!["line"]);
    }

    [Fact]
    public void TooManyArgumentsIsAWarning() =>
        Assert.Single(Of("(define (add a b) (+ a b))\n(add 1 2 3)", "wrong-arity"));

    [Theory]
    [InlineData("(define (add a b) (+ a b))\n(add 1 2)")]
    [InlineData("(define (f a & rest) a)\n(f 1)\n(f 1 2 3)")]
    [InlineData("(define (thunk) 1)\n(thunk)")]
    [InlineData("(define (add a b) (+ a b))\n(apply add (list 1 2))")]
    [InlineData("(define (add a b) (+ a b))\n(define g (lambda (add) (add 1)))")]
    [InlineData("(define (add a b) (+ a b))\n'(add 1)")]
    [InlineData("(define (f a) a)\n(define (f a b) b)\n(f 1 2)")] // defined twice: unknown which
    [InlineData("(define (add a b) (+ a b))\n(cond (add 1) 2 :else 3)")]
    [InlineData("(define (add a b) (+ a b))\n(define (g xs) (add ,@xs))")]
    public void CorrectOrUnknowableCallsAreNotFlagged(string text) => Assert.Empty(Of(text, "wrong-arity"));

    [Fact]
    public void ALocalFunctionsArityIsChecked()
    {
        Assert.Single(Of("(define (outer) (define (inner a b) a) (inner 1))", "wrong-arity"));
        Assert.Empty(Of("(define (outer) (define (inner a b) a) (inner 1 2))", "wrong-arity"));
    }

    [Fact]
    public void AnImportedFunctionsArityIsChecked()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export twice))\n(define (twice x) (* 2 x))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open("file:///main.lsp", "(require lib :refer (twice) :as l)\n(twice 1 2)\n(l/twice)\n(twice 1)");
        var found = Select(client.Notification("textDocument/publishDiagnostics"), "wrong-arity");
        Assert.True(found.Count > 0, client.ToString());
        Assert.Equal([1, 2], found.Select(d => (int)d["range"]!["start"]!["line"]!).Order());
    }

    // A pattern is no call, but what a match looks at and what its clauses give are.
    [Theory]
    [InlineData("(define (one a) a)\n(define (f) (match (one) :else 0))")]
    [InlineData("(define (one a) a)\n(define (f v) (match v x (one)))")]
    [InlineData("(define (one a) a)\n(define (f v) (match v x :when (one) x))")]
    [InlineData("(define (one a) a)\n(define-async (f) (receive x (one)))")]
    [InlineData("(define (one a) a)\n(define-async (f) (receive x x (after 10 (one))))")]
    [InlineData("(define (f v) (match (first v v) :else 0))")]
    [InlineData("(define (f v) (match v x (first x x)))")]
    public void WhatAMatchLooksAtAndGivesIsCheckedForArity(string text) => Assert.Single(Of(text, "wrong-arity"));

    [Theory]
    [InlineData("(defrecord Point (x y))\n(define (f v) (match v (Point x) x (list (Point a) b) a :else 0))")]
    [InlineData("(define (after a) a)\n(define-async (f) (receive (list :a x) x (after 10 1)))")]
    public void APatternIsNotACall(string text) => Assert.Empty(Of(text, "wrong-arity"));

    // What is evaluated in a form is a use of what it names.
    [Theory]
    [InlineData("(define (f) (let (n 2) (flow work (defaults :buffer n) (a (flow/source (list 1))))))")]
    [InlineData("(define (f) (let (n 2) (flow work (a (flow/source (list 1))) (on-error a :retry n))))")]
    [InlineData("(define (f) (let (k :stage) (defstage s :kind k :op :s)))")]
    [InlineData("(define (f items) (pipeline work items (ch/map inc)))")]
    [InlineData("(define (f) (let (items (list 1)) (flow work (pipeline items (ch/map inc)))))")]
    public void AUseInAFlowIsSeen(string text) => Assert.Empty(Of(text, "unused"));

    // ---- unused

    [Fact]
    public void AnUnusedLocalIsAnUnnecessaryHint()
    {
        var found = Assert.Single(Of("(define (f) (let (x 1) 2))", "unused"));
        Assert.Equal(4, (int?)found["severity"]);
        Assert.Equal(1, (int?)found["tags"]![0]);
        Assert.Contains("x", (string?)found["message"]);
        Assert.Equal(18, (int?)found["range"]!["start"]!["character"]);
    }

    [Theory]
    [InlineData("(define (f) (let (_x 1) 2))")]
    [InlineData("(define (f) (let (x 1) x))")]
    [InlineData("(define (f unused-param) 1)")] // parameters are the caller's business
    [InlineData("(define (f) (let (x 1) (lambda () x)))")]
    public void UsedOrExemptLocalsAreNotFlagged(string text) => Assert.Empty(Of(text, "unused"));

    [Fact]
    public void AnUnusedPrivateTopLevelDefinitionIsAHintOnlyInAModuleThatDoesNotExportIt()
    {
        var text = "(module m (export pub))\n(define (pub) (used))\n(define (used) 1)\n(define (helper) 2)\n(define (_ignored) 3)";
        var found = Assert.Single(Of(text, "unused"));
        Assert.Contains("helper", (string?)found["message"]);
        Assert.Equal(1, (int?)found["tags"]![0]);
        // With no module every definition is public.
        Assert.Empty(Of("(define (helper) 2)", "unused"));
    }

    // ---- other files

    [Fact]
    public void ChangingAFileRepublishesTheDiagnosticsOfOpenFilesThatImportIt()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export twice))\n(define (twice x) (* 2 x))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("main.lsp"), "(require lib :refer (twice))\n(twice 1)");
        Assert.Empty(Select(client.Notification("textDocument/publishDiagnostics"), "wrong-arity"));
        client.Open(ws.UriOf("lib.lsp"), "(module lib (export twice))\n(define (twice x y) (* x y))");
        // lib's own diagnostics, then main's again, now with the call wrong.
        var seen = new List<(string?, int)>();
        for (var i = 0; i < 2; i++)
        {
            var published = client.Notification("textDocument/publishDiagnostics");
            seen.Add(((string?)published["uri"], Select(published, "wrong-arity").Count));
        }

        Assert.Contains(seen, s => s.Item1 == ws.UriOf("main.lsp") && s.Item2 == 1);
    }

    [Fact]
    public void ChangingOnlyABodyDoesNotRepublishImporters()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export twice))\n(define (twice x) (* 2 x))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("main.lsp"), "(require lib :refer (twice))\n(twice 1)");
        client.Notification("textDocument/publishDiagnostics");
        client.Open(ws.UriOf("lib.lsp"), "(module lib (export twice))\n(define (twice x) (* 2 x))");
        var first = new[] { client.Notification("textDocument/publishDiagnostics"), client.Notification("textDocument/publishDiagnostics") };
        Assert.Contains(first, n => (string?)n["uri"] == ws.UriOf("main.lsp"));
        // Only the body changes: the next thing published is lib's own, and a later signature change republishes main.
        client.Open(ws.UriOf("lib.lsp"), "(module lib (export twice))\n(define (twice x) (* x 2))");
        client.Open(ws.UriOf("lib.lsp"), "(module lib (export twice))\n(define (twice x y) (* x y))");
        var after = new[] { client.Notification("textDocument/publishDiagnostics"), client.Notification("textDocument/publishDiagnostics"),
            client.Notification("textDocument/publishDiagnostics") };
        Assert.Equal([ws.UriOf("lib.lsp"), ws.UriOf("lib.lsp"), ws.UriOf("main.lsp")], after.Select(n => (string?)n["uri"]));
    }

    [Fact]
    public void ParseErrorsAreNotJoinedByTheOthers()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(foo-bar 1");
        var all = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray();
        Assert.Single(all);
    }
}
