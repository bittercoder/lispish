using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

/// <summary>What an editor does with a macro that declares its shape, in the file and from one it requires.</summary>
public sealed class MacroShapeTests : IDisposable
{
    private const string Macros =
        """
        (module loops (export for-range deftable))
        (defmacro for-range ((name from to) & body)
          (declare (shape ((:name name) from (:outside to)) & body))
          `(map (lambda (,name) ,@body) (range ,from ,to)))
        (defmacro deftable (name & columns)
          (declare (shape (:define name) & (:data column)))
          `(define ,name (quote ,columns)))

        """;

    private const string Require = "(require \"loops.lsp\" :as l)\n";

    private readonly TempWorkspace _files = new();
    public void Dispose() => _files.Dispose();

    private (TestClient Client, ReferencesTests.Marked At, string Uri) Open(string marked)
    {
        _files.Write("loops.lsp", Macros);
        var at = new ReferencesTests.Marked(marked);
        _files.Write("main.lsp", at.Text);
        var uri = _files.UriOf("main.lsp");
        var client = new TestClient();
        client.Initialize(_files.RootUri);
        client.Open(uri, at.Text);
        return (client, at, uri);
    }

    private JsonNode? Ask(string method, string marked)
    {
        var (client, at, uri) = Open(marked);
        using (client)
            return client.Request(method, new JsonObject
            {
                ["textDocument"] = TestClient.Uri(uri),
                ["position"] = TestClient.Position(at.Line, at.Character),
                ["options"] = new JsonObject { ["tabSize"] = 2, ["insertSpaces"] = true }
            })["result"];
    }

    private JsonArray Problems(string source)
    {
        var (client, _, uri) = Open(source);
        using (client)
        {
            while (true)
            {
                var published = client.Notification("textDocument/publishDiagnostics");
                if ((string?)published["uri"] == uri) return published["diagnostics"]!.AsArray();
            }
        }
    }

    [Fact]
    public void ACallThatDoesNotFitIsReportedAtTheWrongPart()
    {
        var problem = Assert.Single(Problems(Require + "(define (f) (l/for-range (i 0 3 9) i))\n"))!;
        Assert.Contains("this is one more than (name from to) takes", (string)problem["message"]!);
        Assert.Equal(32, (int)problem["range"]!["start"]!["character"]!);
    }

    [Fact]
    public void WhatFitsHasNoProblem() => Assert.Empty(Problems(
        Require + "(l/deftable users id name)\n(define (f) (l/for-range (i 0 3) (list i users)))\n"));

    [Fact]
    public void ACompletionOffersWhatTheMacroBinds()
    {
        var items = Ask("textDocument/completion", Require + "(l/for-range (index 0 3) ind^)")!["items"]!.AsArray();
        Assert.Contains("index", items.Select(i => (string)i!["label"]!));
    }

    [Fact]
    public void SignatureHelpShowsTheShape()
    {
        var help = Ask("textDocument/signatureHelp", Require + "(l/for-range (i 0 3) ^)")!;
        Assert.Equal("(l/for-range (name from to) [body...])", (string)help["signatures"]![0]!["label"]!);
        Assert.Equal(1, (int)help["activeParameter"]!);
    }

    [Fact]
    public void ADefinitionThatTheMacroMakesIsInTheOutline()
    {
        var symbols = Ask("textDocument/documentSymbol", Require + "(l/deftable users id)\n^")!.AsArray();
        Assert.Contains("users", symbols.Select(s => (string)s!["name"]!));
    }

    [Fact]
    public void GoToDefinitionFindsWhatTheMacroBindsAndDefines()
    {
        var bound = Ask("textDocument/definition", Require + "(l/for-range (i 0 3) (print ^i))")!;
        Assert.Equal(14, (int)bound["range"]!["start"]!["character"]!);
        var defined = Ask("textDocument/definition", Require + "(l/deftable users id)\n(print us^ers)")!;
        Assert.Equal(1, (int)defined["range"]!["start"]!["line"]!);
    }

    [Fact]
    public void RenameFollowsWhatTheMacroBinds()
    {
        var (client, at, uri) = Open(Require + "(define i 9)\n(l/for-range (^i 0 i) (print i))\n(print i)\n");
        using (client)
        {
            var changes = client.Request("textDocument/rename", new JsonObject
            {
                ["textDocument"] = TestClient.Uri(uri),
                ["position"] = TestClient.Position(at.Line, at.Character),
                ["newName"] = "n"
            })["result"]!["changes"]![uri]!.AsArray();
            // The binding and the body. The i that the range goes to, and the one after the call, are the one around it.
            Assert.Equal(["2:14", "2:28"], changes
                .Select(c => $"{c!["range"]!["start"]!["line"]}:{c["range"]!["start"]!["character"]}").Order());
        }
    }

    [Fact]
    public void AnAwaitWhereALibraryMacroCannotWaitIsStillReported()
    {
        var problem = Assert.Single(Problems("(define (f x) (when x (await (timeout 1))))\n(f 1)\n"))!;
        Assert.StartsWith("this waits, and the function around it cannot", (string)problem["message"]!);
    }

    [Fact]
    public void AnAwaitThatAShapedMacroMayMoveIntoAsyncCodeIsNotReported() => Assert.Empty(Problems(
        """
        (defmacro bg (& body) (declare (shape & body)) `(go ,@body))
        (defmacro later (x) (declare (shape x)) `(async-lambda () ,x))
        (define (f) (bg (await (timeout 1))))
        (define (g) (later (await (timeout 1))))

        """));

    [Fact]
    public void AnAwaitInALambdaWrittenInAShapedMacrosArgumentIsReported()
    {
        var problems = Problems(Require + "(define-async (f) (l/for-range (i 0 3) (lambda () (await (timeout i)))))\n");
        Assert.StartsWith("this waits, and the function around it cannot", (string)Assert.Single(problems)!["message"]!);
    }

    [Theory]
    [InlineData("(-> 5 (clamp 0 10))")]
    [InlineData("(->> 10 (clamp 5 0))")]
    [InlineData("(doto 5 (clamp 0 10) (when))")]
    [InlineData("(-> 5 (clamp 0 10) (-> (clamp 1 2)))")]
    [InlineData("(-> true (when))")]
    public void AStepThatIsThreadedIntoIsNotCheckedWithoutWhatIsThreaded(string code) => Assert.Empty(Problems(
        "(defmacro clamp (x low high) (declare (shape x low high)) `(max ,low (min ,x ,high)))\n" + code + "\n"));

    [Theory]
    [InlineData("(require \"own.lsp\" :refer (when unless))")]
    [InlineData("(require \"own.lsp\" :rename ((w when) (u unless)))")]
    [InlineData("(require \"plain.lsp\")")]
    public void WhatARequireBringsUnderALibraryMacrosNameIsNotTheLibrarys(string require)
    {
        _files.Write("own.lsp", "(module own (export when unless w u))\n"
            + "(define (when) 1)\n(defmacro unless (a) a)\n(define (w) 1)\n(defmacro u (a) a)\n");
        _files.Write("plain.lsp", "(define (when) 1)\n(defmacro unless (a) a)\n");
        Assert.Empty(Problems(require + "\n(when)\n(unless 1)\n"));
        var hover = Ask("textDocument/hover", require + "\n(wh^en)");
        Assert.DoesNotContain("test", (string?)hover?["contents"]?["value"] ?? "");
        var help = Ask("textDocument/signatureHelp", require + "\n(when ^)");
        Assert.DoesNotContain("test", help?.ToJsonString() ?? "");
    }

    [Theory]
    [InlineData("(define (f when) (when ^))")]
    [InlineData("(define (f) (let (unless (lambda (a) a)) (unless ^)))")]
    public void SignatureHelpIsNotTheMacrosWhereALocalHasTakenTheName(string code)
    {
        var help = Ask("textDocument/signatureHelp", code);
        Assert.DoesNotContain("test", help?.ToJsonString() ?? "");
    }

    [Fact]
    public void HoverShowsTheShape()
    {
        var hover = Ask("textDocument/hover", Require + "(l/for-r^ange (i 0 3) i)")!;
        Assert.Contains("(l/for-range (name from to) [body...])", (string)hover["contents"]!["value"]!);
    }

    [Fact]
    public void FormattingIndentsTheBodyUnderTheMacro()
    {
        var edits = Ask("textDocument/formatting", Require + "(l/for-range (i 0 3)\n(print i))\n^")!.AsArray();
        Assert.Contains("\n  (print i)", (string)Assert.Single(edits)!["newText"]!);
    }
}
