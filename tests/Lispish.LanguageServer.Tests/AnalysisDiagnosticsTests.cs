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
        var found = Assert.Single(Of("(def x 1)\n(foo-bar 1)", "undefined-symbol"));
        Assert.Equal(2, (int?)found["severity"]);
        Assert.Contains("foo-bar", (string?)found["message"]);
        Assert.Equal(1, (int?)found["range"]!["start"]!["line"]);
        Assert.Equal(1, (int?)found["range"]!["start"]!["character"]);
        Assert.Equal(8, (int?)found["range"]!["end"]!["character"]);
    }

    [Theory]
    [InlineData("(map inc (list 1 2))")]
    [InlineData("(if true 1 2)")]
    [InlineData("(defn f [x] (g x))\n(defn g [x] x)")]
    [InlineData("(def x '(a b c))\n(def y (quote (d e)))")]
    [InlineData("(Math:Abs -1)")]
    [InlineData("(Console:WriteLine \"x\")")]
    [InlineData("(System.Math:Abs -1)")]
    [InlineData("(let [x 1 y 2] (+ x y))")]
    [InlineData("(defmacro swap [a b] `(list ~b ~a))\n(swap 1 2)")]
    [InlineData("(defmacro my-let1 [n v & body] `(let [~n ~v] ~@body))\n(my-let1 q 1 (+ q 1))")]
    [InlineData("(defrecord point [x y])\n(def p (make-point 1 2))\n(:x p)\n(point? p)")]
    [InlineData("(defunion shape (circle r) (rect w h))\n(def c (circle 1))\n(:r c)\n(rect? c)\n(shape? c)")]
    [InlineData("(defunion shape (circle r) (rect w h))\n(match (circle 1) (circle r) r (rect w h) w)")]
    [InlineData("(defunion IntOrText long string)\n(match (new IntOrText 1) (long n) n (string s) 0)")]
    [InlineData("(defunion shape (circle r) (rect w h))\n(defunion box (boxed v) (none))\n(match (boxed (circle 1)) (boxed (circle r)) :when (> r 0) r (boxed _) 0 (none) 0)")]
    [InlineData("(match 1 (or (long n) (double n)) :when (> n 0) n :else 0)")]
    [InlineData("(match \"a\" (string s :Length n) n :else 0)")]
    [InlineData("(defrecord point [x y])\n(match (point 1 2) (point a b) (+ a b))")]
    [InlineData("(match (list 1 2 3) (list a & more) (cons a more) (list) 0)")]
    [InlineData("(match (mutable-dict (\"a\" 1)) (dict \"a\" v) v :else 0)")]
    [InlineData("(def limit 3)\n(match 3 (== limit) 1 (? even? n) n (? (fn [q] (> q 1))) 2 (number n) n :else 0)")]
    [InlineData("(match 3 (and (integer n) (not 4)) n (app inc m) m 'a 1 :else 0)")]
    [InlineData("(defpattern positive [p] `(and (number ~p) (? (fn [x#] (> x# 0)))))\n(match 3 (positive n) n :else 0)")]
    [InlineData("(defunion Num :struct long string (:members (method Twice [this (by long)] long (* by 2)) (static Of [(n long)] Num (new Num n))))\n(.Twice (new Num 1) 2)")]
    [InlineData("(defclass Shape (:closed))\n(defclass Circle (:extends Shape))\n(match (new Circle) (Circle c) 1)")]
    [InlineData("(defn f [] (defn g [] 1) (g))")]
    [InlineData("(try (raise-error \"x\") (catch Exception e (str e)))")]
    [InlineData("(doseq [i (list 1 2)] (println i))")]
    [InlineData("(defn-async f [] (await (Task:Delay 1)))")]
    [InlineData("(defclass counter (property count int) (method bump [this] void (set! (.count this) (+ (.count this) 1))))")]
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
        var found = Of("(defmacro m [] `(do (import System.Text.StringBuilder :as builder) (defclass ~'thing) "
            + "(list (new builder) (typeof builder) (cast builder nil) (as thing 1) (new thing))))\n"
            + "(defn f [] (m))\n(f)\n(nope-here 1)", "undefined-symbol");
        Assert.Contains("nope-here", (string?)Assert.Single(found)["message"]);
    }

    [Fact]
    public void AnUnknownSystemTypeIsStillFlaggedBesideAliasesThatAMacroDefines()
    {
        var found = Of("(defmacro m [] `(do (import System.Text.StringBuilder :as builder) (new builder)))\n"
            + "(defn f [] (m))\n(new System.Nope)", "unknown-type");
        Assert.Contains("System.Nope", (string?)Assert.Single(found)["message"]);
    }

    [Fact]
    public void NamesImportedByReferAndAliasAreKnown()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export twice thrice))\n(defn twice [x] (* 2 x))\n(defn thrice [x] (* 3 x))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open("file:///main.lsp", "(require lib :refer (twice) :as l)\n(twice 1)\n(l/thrice 2)\n(l/missing 3)");
        var found = Select(client.Notification("textDocument/publishDiagnostics"), "undefined-symbol");
        Assert.DoesNotContain(found, d => ((string?)d["message"])!.Contains("twice") || ((string?)d["message"])!.Contains("thrice"));
    }

    [Fact]
    public void ANameExportedWithoutADefinitionIsNotTakenForAMacro()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export ghost))\n(defn other [] 1)"));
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
        client.Open(Uri, "(defn f [x] (+ x 1))\n(f 1)\n(nope 2)");
        var found = Select(client.Notification("textDocument/publishDiagnostics"), "undefined-symbol");
        Assert.Single(found);
        Assert.Equal(0, client.Server.ExpansionRuns);
    }

    [Fact]
    public void AFileWithAMacroDoesExpansionWork()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(defmacro swap [a b] `(list ~b ~a))\n(swap 1 2)");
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
    [InlineData("(defendpoints E (get \"/a\" [] string (nope 1)))")]
    [InlineData("(defendpoints E (:prefix \"/p\") (post \"/a/{id}\" [(id int)] (:meta (Authorize)) (nope id)))")]
    [InlineData("(service System.Object :scoped (fn [provider] (nope provider)))")]
    [InlineData("(go (nope 1))")]
    [InlineData("(defn f [] (while true (nope)))")]
    [InlineData("(defn f [c] (<! (nope c)))")]
    [InlineData("(defn f [c] (>! c (nope 1)))")]
    [InlineData("(defn-async f [] (delay-async (nope)))")]
    [InlineData("(defn f [c] (doseq-chan [x c] (nope x)))")]
    [InlineData("(defn f [c] (select ((<! c) x (nope x))))")]
    [InlineData("(defn f [c] (select :priority ((>! c 1) [sent ch] (list sent ch)) (:default (nope))))")]
    [InlineData("(defn f [c] (select ((nope c) x x)))")]
    [InlineData("(defn-async f [] (receive (list :a x) (nope x)))")]
    [InlineData("(defn-async f [] (receive x :when (nope x) x (after 10 1)))")]
    [InlineData("(defn-async f [] (receive x x (after 10 (nope))))")]
    [InlineData("(defserver s (init [n] (nope n)))")]
    [InlineData("(defserver s (init [] 1) (call (list :a k) state (reply (nope k) state)))")]
    [InlineData("(defserver s (init [] 1) (tell k state :when (nope k) (noreply state)))")]
    [InlineData("(defserver s (init [] 1) (info k state (noreply (nope k state))))")]
    [InlineData("(defserver s (init [] 1) (terminate reason state (nope reason state)))")]
    [InlineData("(defn f [v] (match v (list a b) (nope a b) :else 0))")]
    [InlineData("(defn f [v] (match v x :when (nope x) x :else 0))")]
    [InlineData("(defpattern positive [n] (list '? (nope) n))")]
    [InlineData("(defn f [x] (check-arg x (nope x) \"a number\"))")]
    [InlineData("(flow work (a (flow/source (nope))))")]
    [InlineData("(flow work \"doc\" (a (flow/source (list 1))) (b \"doc\" (flow/map (fn [x] (nope x))) :in a))")]
    [InlineData("(pipeline work (list 1) (ch/map (fn [x] (nope x))))")]
    [InlineData("(defstage twice :kind :stage :op :twice :run (fn [x] (nope x)))")]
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
    [InlineData("(defn f [] (match (nope) :else 0))")]
    [InlineData("(defn-async f [] (receive x (nope x)))")]
    public void AnUndefinedNameInTheBodyOfAFormIsAWarning(string text)
    {
        var found = Assert.Single(Of(text, "undefined-symbol"));
        Assert.Contains("'nope'", (string?)found["message"]);
    }

    // What running a using would refuse of how it is written is reported without running it, once.
    [Theory]
    [InlineData("(using x 1)", "this is not a vector of names and values")]
    [InlineData("(defn f [] (using x 1))", "this is not a vector of names and values")]
    [InlineData("(defn f [] (using) 1)", "using needs a vector of names and values")]
    [InlineData("(defn f [] (using [a] 1))", "using: a has no value")]
    [InlineData("(defn f [] (using [1 2] 3))", "using: expected a name to bind, got 1")]
    public void AUsingThatIsWrittenWronglyIsReported(string text, string message)
    {
        var found = Assert.Single(Of(text, "bad-form").Concat(Of(text, "undefined-symbol")));
        Assert.StartsWith(message, (string?)found["message"]);
    }

    // The words and names that those forms are written with are not reported, as calls or otherwise.
    [Theory]
    [InlineData("(defn get [a] a)\n(defendpoints E (get \"/a\" [] string (ok \"x\")) (delete \"/a/{id}\" [(id int)] (no-content)))")]
    [InlineData("(defn call [a] a)\n(defn init [] 1)\n(defserver s (init [] 1) (call :n state (reply 1 state)) (tell :x state (noreply state)))")]
    [InlineData("(defserver s (init [] 1))\n(defn-async f [] (await (call (spawn s) :n)))")]
    [InlineData("(defn-async f [c] (select ((<! c) [value ch] (list value ch)) ((>! c 1) sent sent) (:default nil)))")]
    [InlineData("(defn-async f [] (receive (list :a x) x (after 10 :no)))")]
    [InlineData("(defn f [v] (match v (and x (? number?)) x (or 1 2) 2 (not nil) 3 _ 4))")]
    [InlineData("(defpattern positive [n] (list 'and (list '? 'pos?) n))\n(defn f [v] (match v (positive n) n :else 0))")]
    [InlineData("(flow work (defaults :buffer 2) (a (flow/source (list 1))) (b (flow/map inc) :in a) (on-error b :retry 2))")]
    [InlineData("(flow work (defaults :dead-letter errors) (a (flow/source (list 1))) (errors (flow/sink print) :in a))")]
    [InlineData("(def items (list 1))\n(flow work (pipeline :in a (ch/map inc)) (a (flow/source items)))")]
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
            .Concat(new[] { "src/Lispish.Web/web.lsp", "examples/todo-api/todo.lsp", "examples/unions/unions.lsp",
                "examples/coffee-shop/shop.lsp" }).ToArray();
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
        var found = Assert.Single(Of("(defn add [a b] (+ a b))\n(add 1)", "wrong-arity"));
        Assert.Equal(2, (int?)found["severity"]);
        Assert.Contains("add", (string?)found["message"]);
        Assert.Contains("2", (string?)found["message"]);
        Assert.Equal(1, (int?)found["range"]!["start"]!["line"]);
    }

    [Fact]
    public void TooManyArgumentsIsAWarning() =>
        Assert.Single(Of("(defn add [a b] (+ a b))\n(add 1 2 3)", "wrong-arity"));

    [Theory]
    [InlineData("(defn add [a b] (+ a b))\n(add 1 2)")]
    [InlineData("(defn f [a & rest] a)\n(f 1)\n(f 1 2 3)")]
    [InlineData("(defn thunk [] 1)\n(thunk)")]
    [InlineData("(defn add [a b] (+ a b))\n(apply add (list 1 2))")]
    [InlineData("(defn add [a b] (+ a b))\n(def g (fn [add] (add 1)))")]
    [InlineData("(defn add [a b] (+ a b))\n'(add 1)")]
    [InlineData("(defn f [a] a)\n(defn f [a b] b)\n(f 1 2)")] // defined twice: unknown which
    [InlineData("(defn add [a b] (+ a b))\n(defn g [xs] (add ~@xs))")]
    public void CorrectOrUnknowableCallsAreNotFlagged(string text) => Assert.Empty(Of(text, "wrong-arity"));

    [Theory]
    [InlineData("(cond (add 1) 2 :else 3)")]
    [InlineData("(cond true (add 1) :else 3)")]
    public void ACallWrittenAsATestOrResultOfCondIsChecked(string call) =>
        Assert.Single(Of("(defn add [a b] (+ a b))\n" + call, "wrong-arity"));

    [Fact]
    public void ALocalFunctionsArityIsChecked()
    {
        Assert.Single(Of("(defn outer [] (defn inner [a b] a) (inner 1))", "wrong-arity"));
        Assert.Empty(Of("(defn outer [] (defn inner [a b] a) (inner 1 2))", "wrong-arity"));
    }

    [Fact]
    public void AnImportedFunctionsArityIsChecked()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export twice))\n(defn twice [x] (* 2 x))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open("file:///main.lsp", "(require lib :refer (twice) :as l)\n(twice 1 2)\n(l/twice)\n(twice 1)");
        var found = Select(client.Notification("textDocument/publishDiagnostics"), "wrong-arity");
        Assert.True(found.Count > 0, client.ToString());
        Assert.Equal([1, 2], found.Select(d => (int)d["range"]!["start"]!["line"]!).Order());
    }

    // A pattern is no call, but what a match looks at and what its clauses give are.
    [Theory]
    [InlineData("(defn one [a] a)\n(defn f [] (match (one) :else 0))")]
    [InlineData("(defn one [a] a)\n(defn f [v] (match v x (one)))")]
    [InlineData("(defn one [a] a)\n(defn f [v] (match v x :when (one) x))")]
    [InlineData("(defn one [a] a)\n(defn-async f [] (receive x (one)))")]
    [InlineData("(defn one [a] a)\n(defn-async f [] (receive x x (after 10 (one))))")]
    [InlineData("(defn f [v] (match (first v v) :else 0))")]
    [InlineData("(defn f [v] (match v x (first x x)))")]
    public void WhatAMatchLooksAtAndGivesIsCheckedForArity(string text) => Assert.Single(Of(text, "wrong-arity"));

    [Theory]
    [InlineData("(defrecord Point [x y])\n(defn f [v] (match v (Point x) x (list (Point a) b) a :else 0))")]
    [InlineData("(defn after [a] a)\n(defn-async f [] (receive (list :a x) x (after 10 1)))")]
    public void APatternIsNotACall(string text) => Assert.Empty(Of(text, "wrong-arity"));

    // What is evaluated in a form is a use of what it names.
    [Theory]
    [InlineData("(defn f [] (let [n 2] (flow work (defaults :buffer n) (a (flow/source (list 1))))))")]
    [InlineData("(defn f [] (let [n 2] (flow work (a (flow/source (list 1))) (on-error a :retry n))))")]
    [InlineData("(defn f [] (let [k :stage] (defstage s :kind k :op :s)))")]
    [InlineData("(defn f [items] (pipeline work items (ch/map inc)))")]
    [InlineData("(defn f [] (let [items (list 1)] (flow work (pipeline items (ch/map inc)))))")]
    public void AUseInAFlowIsSeen(string text) => Assert.Empty(Of(text, "unused"));

    // ---- unused

    [Fact]
    public void AnUnusedLocalIsAnUnnecessaryHint()
    {
        var found = Assert.Single(Of("(defn f [] (let [x 1] 2))", "unused"));
        Assert.Equal(4, (int?)found["severity"]);
        Assert.Equal(1, (int?)found["tags"]![0]);
        Assert.Contains("x", (string?)found["message"]);
        Assert.Equal(17, (int?)found["range"]!["start"]!["character"]);
    }

    [Theory]
    [InlineData("(defn f [] (let [_x 1] 2))")]
    [InlineData("(defn f [] (let [x 1] x))")]
    [InlineData("(defn f [unused-param] 1)")] // parameters are the caller's business
    [InlineData("(defn f [] (let [x 1] (fn [] x)))")]
    public void UsedOrExemptLocalsAreNotFlagged(string text) => Assert.Empty(Of(text, "unused"));

    [Fact]
    public void AnUnusedPrivateTopLevelDefinitionIsAHintOnlyInAModuleThatDoesNotExportIt()
    {
        var text = "(module m (export pub))\n(defn pub [] (used))\n(defn used [] 1)\n(defn helper [] 2)\n(defn _ignored [] 3)";
        var found = Assert.Single(Of(text, "unused"));
        Assert.Contains("helper", (string?)found["message"]);
        Assert.Equal(1, (int?)found["tags"]![0]);
        // With no module every definition is public.
        Assert.Empty(Of("(defn helper [] 2)", "unused"));
    }

    // ---- other files

    [Fact]
    public void ChangingAFileRepublishesTheDiagnosticsOfOpenFilesThatImportIt()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export twice))\n(defn twice [x] (* 2 x))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("main.lsp"), "(require lib :refer (twice))\n(twice 1)");
        Assert.Empty(Select(client.Notification("textDocument/publishDiagnostics"), "wrong-arity"));
        client.Open(ws.UriOf("lib.lsp"), "(module lib (export twice))\n(defn twice [x y] (* x y))");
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
    public void AWriteToAnAtomAddedInALoadingFileRepublishesTheAtomsFile()
    {
        const string Shared = "(define counter (atom 0))\n(defn f [(n :type String)] :returns String n)\n(f (deref counter))";
        using var ws = new TempWorkspace(("shared.lsp", Shared), ("main.lsp", "(load \"shared.lsp\")"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("shared.lsp"), Shared);
        Assert.Single(Select(client.Notification("textDocument/publishDiagnostics"), "wrong-type"));
        client.Open(ws.UriOf("main.lsp"), "(load \"shared.lsp\")\n(reset! counter \"one\")");
        var published = new[] { client.Notification("textDocument/publishDiagnostics"), client.Notification("textDocument/publishDiagnostics") };

        var again = Assert.Single(published, n => (string?)n["uri"] == ws.UriOf("shared.lsp"));
        Assert.Empty(Select(again, "wrong-type"));

        // Closed unsaved, the write is gone, and the file is told so.
        client.Notify("textDocument/didClose", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = ws.UriOf("main.lsp") } });
        var after = new[] { client.Notification("textDocument/publishDiagnostics"), client.Notification("textDocument/publishDiagnostics") };
        var restored = Assert.Single(after, n => (string?)n["uri"] == ws.UriOf("shared.lsp"));
        Assert.Single(Select(restored, "wrong-type"));
    }

    [Fact]
    public void ChangingOnlyABodyDoesNotRepublishImporters()
    {
        using var ws = new TempWorkspace(("lib.lsp", "(module lib (export twice))\n(defn twice [x] (* 2 x))"));
        using var client = new TestClient();
        client.Initialize(ws.RootUri, [ws.RootUri]);
        client.Open(ws.UriOf("main.lsp"), "(require lib :refer (twice))\n(twice 1)");
        client.Notification("textDocument/publishDiagnostics");
        client.Open(ws.UriOf("lib.lsp"), "(module lib (export twice))\n(defn twice [x] (* 2 x))");
        var first = new[] { client.Notification("textDocument/publishDiagnostics"), client.Notification("textDocument/publishDiagnostics") };
        Assert.Contains(first, n => (string?)n["uri"] == ws.UriOf("main.lsp"));
        // Only the body changes: the next thing published is lib's own, and a later signature change republishes main.
        client.Open(ws.UriOf("lib.lsp"), "(module lib (export twice))\n(defn twice [x] (* x 2))");
        Assert.Equal(ws.UriOf("lib.lsp"), (string?)client.Notification("textDocument/publishDiagnostics")["uri"]);
        client.Open(ws.UriOf("lib.lsp"), "(module lib (export twice))\n(defn twice [x y] (* x y))");
        var after = new[] { client.Notification("textDocument/publishDiagnostics"), client.Notification("textDocument/publishDiagnostics") };
        Assert.Equal([ws.UriOf("lib.lsp"), ws.UriOf("main.lsp")], after.Select(n => (string?)n["uri"]));
    }

    [Fact]
    public void WhatIsWrittenOfAnUnclosedFormIsJudgedBesideTheParseError()
    {
        using var client = new TestClient();
        client.Initialize();
        client.Open(Uri, "(foo-bar 1");
        var all = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray();
        Assert.Equal([null, "undefined-symbol"], all.Select(d => (string?)d!["code"]));
    }
}
