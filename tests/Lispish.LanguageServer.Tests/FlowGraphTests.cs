using System.Text.Json.Nodes;

namespace Lispish.LanguageServer.Tests;

public class FlowGraphTests
{
    private const string Uri = "file:///flows.lsp";

    private static FlowForm One(string text) => Assert.Single(Flows.Find(text));

    private static string[] Ids(FlowForm form) => [.. form.Nodes.Select(n => n.Id)];

    private const string Triage = """
        (flow triage
          (defaults :buffer 64 :on-error :skip)
          (numbers (flow/source (list 1 200 3)))
          (route   (flow/split classify :ports #(:urgent :normal)) :in numbers)
          (slow    (flow/map inc :parallel 2) :in #(route :normal))
          (all     (flow/merge) :in #(route :urgent) (slow :buffer 10 :slide))
          (done    (flow/sink println) :in all)
          (on-error slow :retry 3 :backoff 200 :then :skip))
        """;

    [Fact]
    public void NodesOfAFlowAreReadWithKindsAndInputs()
    {
        var form = One(Triage);
        Assert.Equal("triage", form.Name);
        Assert.False(form.IsPipeline);
        Assert.Equal(["numbers", "route", "slow", "all", "done"], Ids(form));
        Assert.Equal(["source", "split", "stage", "merge", "sink"], form.Nodes.Select(n => n.Kind));
        Assert.Equal("map", form.Nodes[2].Op);
        var all = form.Nodes[3];
        Assert.Equal(["route", "slow"], all.In.Select(r => r.From));
        Assert.Equal("urgent", all.In[0].Port);
        Assert.Equal(10, all.In[1].Buffer);
        Assert.Equal("slide", all.In[1].Overflow);
        Assert.Empty(form.Problems);
    }

    [Fact]
    public void ANodeRangeCoversItsClauseAndItsIdRangeTheId()
    {
        var form = One(Triage);
        var route = form.Nodes[1];
        Assert.StartsWith("(route", Triage[route.Start..route.End]);
        Assert.EndsWith(")", Triage[route.Start..route.End]);
        Assert.Equal("route", Triage[route.IdStart..route.IdEnd]);
    }

    [Fact]
    public void ChClausesAndQualifiedStagesAreRecognised()
    {
        var form = One("(flow f (a (ch/source xs)) (b (ch/map inc) :in a) (c (flow/mult) :in b) (d (flow/pub key :ports #(:x)) :in c) (e (flow/subflow g) :in #(d :x)))");
        Assert.Equal(["source", "stage", "mult", "pub", "subflow"], form.Nodes.Select(n => n.Kind));
    }

    [Fact]
    public void APipelineGeneratesIdsFromFunctionNames()
    {
        var form = One("""
            (pipeline crawl
              pages
              (ch/mapcat fetch-links :parallel 8)
              (ch/filter keep?)
              (ch/batch 100)
              (ch/each println))
            """);
        Assert.True(form.IsPipeline);
        Assert.Equal(["pages", "fetch-links", "keep?", "batch", "println"], Ids(form));
        Assert.Equal(["source", "stage", "stage", "stage", "stage"], form.Nodes.Select(n => n.Kind));
        Assert.Equal(["pages", "fetch-links", "keep?", "batch"], form.Nodes.Skip(1).Select(n => n.In.Single().From));
    }

    [Fact]
    public void PipelineIdsAreMadeUniqueAndHonourExplicitIds()
    {
        var form = One("""
            (pipeline numbers-out
              (list 1 2 3)
              (ch/map (lambda (x) (* x 2)))
              (ch/map (lambda (x) (+ x 1)) :id bump)
              (ch/map (lambda (x) (- x 1)))
              (ch/sink println))
            """);
        Assert.Equal(["source", "map", "bump", "map-2", "println"], Ids(form));
    }

    [Fact]
    public void APipelineClauseInAFlowStartsFromAReference()
    {
        var form = One("""
            (flow mixed
              (numbers (flow/source (list 1 2 3)))
              (route   (flow/split kind-of :ports #(:big :small)) :in numbers)
              (pipeline :in #(route :big) (ch/map inc) (ch/each println))
              (little  (flow/sink println) :in #(route :small)))
            """);
        Assert.Equal(["numbers", "route", "inc", "println", "little"], Ids(form));
        Assert.Equal("route", form.Nodes[2].In.Single().From);
        Assert.Equal("big", form.Nodes[2].In.Single().Port);
        Assert.Empty(form.Problems);
    }

    [Fact]
    public void ADotMethodPipelineStepGivesTheMethodNameAsItsId()
    {
        var form = One("(pipeline p xs (ch/map .ToUpper) (ch/sink println))");
        Assert.Equal(["xs", "ToUpper", "println"], Ids(form));
    }

    [Fact]
    public void TheMacroIdsAreTheOnesTheExtractorMakes()
    {
        string[] docs =
        [
            Triage,
            "(pipeline p (list 1) (ch/map inc) (ch/map inc) (ch/map (lambda (x) x) :id inc-2) (ch/map inc) (ch/sink println))",
            "(pipeline p src (ch/map str) (ch/filter even?) (ch/batch 3) (ch/distinct) (ch/each println))",
            "(flow mixed (numbers (flow/source (list 1 2 3))) (route (flow/split kind-of :ports #(:big :small)) :in numbers) (pipeline :in #(route :big) (ch/map inc) (ch/each println)) (little (flow/sink println) :in #(route :small)))"
        ];
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define (classify x) x) (define (kind-of x) x) (define src (list 1)) (define pages (list 1))");
        foreach (var doc in docs)
        {
            var form = One(doc);
            var evaluated = evaluator.EvalAll($"(get {doc.Trim()} :order)").ToString();
            Assert.Equal(evaluated, "#(" + string.Join(" ", Ids(form)) + ")");
        }
    }

    [Fact]
    public void TheStageTableIsTheOneTheLanguageHolds()
    {
        using var evaluator = new Evaluator();
        string Eval(string code) => ((StringValue)evaluator.EvalAll(code)).Value;
        var ops = Eval("(join \" \" (sort (lambda (a b) (< (System.String:CompareOrdinal a b) 0)) (map (lambda (e) (.Substring (str (get e :op)) 1)) (vals (flow/stages)))))");
        Assert.Equal(ops, string.Join(" ", Flows.StageTable.Keys.Order(StringComparer.Ordinal)));
        foreach (var (op, (kind, args, fnArg)) in Flows.StageTable)
        {
            Assert.Equal(kind, Eval($"(.Substring (str (get (flow/stage :{op}) :kind)) 1)"));
            Assert.Equal(args.ToString(), Eval($"(str (count (get (flow/stage :{op}) :args)))"));
            var names = Eval($"(join \" \" (map str (get (flow/stage :{op}) :args)))").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var fn = Eval($"(let (e (flow/stage :{op})) (if (get e :fn-arg) (str (get e :fn-arg)) \"\"))");
            Assert.Equal(fnArg, fn == "" ? -1 : Array.IndexOf(names, fn));
        }
    }

    // ---- diagnostics

    [Fact]
    public void AnUnboundInputIsAProblemOnTheReference()
    {
        var text = "(flow f (a (flow/source xs)) (b (flow/map inc) :in aa) (c (flow/sink println) :in b))";
        var problem = Assert.Single(One(text).Problems, p => p.Code == "unbound-input");
        Assert.Equal("aa", text[problem.Start..problem.End]);
        Assert.Contains("did you mean", problem.Message);
    }

    [Fact]
    public void ADuplicateIdIsAProblemOnTheSecondClause()
    {
        var text = "(flow f (a (flow/source xs)) (a (flow/sink println) :in a))";
        var problem = Assert.Single(One(text).Problems, p => p.Code == "duplicate-id");
        Assert.Equal("a", text[problem.Start..problem.End]);
        Assert.True(problem.Start > text.IndexOf("(a (flow/sink"));
    }

    [Fact]
    public void InputCountsAreChecked()
    {
        var text = "(flow f (a (flow/source xs) :in b) (b (flow/map inc)) (c (flow/sink println) :in b))";
        var form = One(text);
        Assert.Contains(form.Problems, p => p.Code == "input-arity" && text[p.Start..p.End] == "a");
        Assert.Contains(form.Problems, p => p.Code == "input-arity" && text[p.Start..p.End] == "b");
    }

    [Fact]
    public void AnUnreadOutputIsAnError()
    {
        var text = "(flow f (a (flow/source xs)) (b (flow/map inc) :in a))";
        var problem = Assert.Single(One(text).Problems);
        Assert.Equal("unread-output", problem.Code);
        Assert.False(problem.IsWarning);
        Assert.Equal("b", text[problem.Start..problem.End]);
    }

    [Fact]
    public void AnUnknownStageIsAProblem()
    {
        var text = "(flow f (a (flow/source xs)) (b (flow/mapp inc) :in a))";
        Assert.Contains(One(text).Problems, p => p.Code == "unknown-kind" && text[p.Start..p.End] == "(flow/mapp inc)");
    }

    [Fact]
    public void ACycleIsAProblem()
    {
        var text = "(flow f (a (flow/source xs)) (b (flow/merge) :in a d) (c (flow/mult) :in b) (d (flow/map inc) :in c) (e (flow/sink println) :in c))";
        Assert.Contains(One(text).Problems, p => p.Code == "cycle");
    }

    [Fact]
    public void APortThatIsNotOfferedIsAProblem()
    {
        var text = "(flow f (a (flow/source xs)) (r (flow/split k :ports #(:x :y)) :in a) (b (flow/sink println) :in #(r :z)) (c (flow/sink println) :in #(r :x)) (d (flow/sink println) :in #(r :y)))";
        Assert.Contains(One(text).Problems, p => p.Code == "port-not-offered");
    }

    [Fact]
    public void ValidFlowsHaveNoProblems()
    {
        Assert.Empty(One(Triage).Problems);
        Assert.Empty(One("(pipeline p xs (ch/map inc) (ch/sink println))").Problems);
    }

    [Fact]
    public void TheErrorsAreTheOnesTheRealMacroRaises()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define xs (list 1))");
        foreach (var doc in new[]
                 {
                     "(flow f (a (flow/source xs)) (b (flow/map inc) :in aa) (c (flow/sink println) :in b))",
                     "(flow f (a (flow/source xs) :in a) (c (flow/sink println) :in a))",
                     "(flow f (a (flow/source xs)) (b (flow/merge) :in a c) (c (flow/map inc) :in b) (d (flow/sink println) :in c))",
                     "(flow f (a (flow/source xs)) (r (flow/split inc :ports #(:x)) :in a) (b (flow/sink println) :in #(r :z)))",
                     "(flow f (a (flow/source xs)) (b (flow/map inc) :in a))",
                 })
        {
            Assert.Contains(One(doc).Problems, p => !p.IsWarning);
            Assert.ThrowsAny<Exception>(() => evaluator.EvalAll(doc));
        }

        var valid = "(flow f (a (flow/source xs)) (b (flow/sink println) :in a))";
        Assert.Empty(One(valid).Problems);
        evaluator.EvalAll(valid);
    }

    // ---- mermaid

    [Fact]
    public void MermaidIsTheSameAsTheRendererOfTheRealGraph()
    {
        string[] docs =
        [
            Triage,
            "(pipeline crawl pages (ch/mapcat fetch-links :parallel 8) (ch/filter keep?) (ch/batch 100) (ch/each println))",
            "(flow g (a (flow/source xs)) (b (flow/map inc :label \"Add one\") :in a) (c (flow/sink println) :in b))"
        ];
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define (classify x) x) (define (kind-of x) x) (define xs (list 1)) (define pages (list 1)) (define (fetch-links p) p) (define (keep? x) x)");
        foreach (var doc in docs)
        {
            var expected = ((Lispish.StringValue)evaluator.EvalAll($"(flow/->mermaid {doc.Trim()})")).Value;
            Assert.Equal(expected, Flows.Mermaid(One(doc)));
        }
    }

    // ---- protocol

    private static TestClient Open(string text)
    {
        var client = new TestClient();
        client.Initialize();
        client.Open(Uri, text);
        return client;
    }

    private static JsonNode GraphAt(TestClient client, int line, int character) =>
        client.Request("lispish/flowGraph", new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["position"] = TestClient.Position(line, character) })["result"]!;

    [Fact]
    public void FlowGraphGivesTheNodesEdgesAndMermaidOfTheFormAtAPosition()
    {
        using var client = Open("(define x 1)\n" + Triage);
        var graph = GraphAt(client, 4, 4);
        Assert.Equal("triage", (string?)graph["name"]);
        Assert.Equal(1, (int?)graph["range"]!["start"]!["line"]);
        var nodes = graph["nodes"]!.AsArray();
        Assert.Equal(5, nodes.Count);
        Assert.Equal("route", (string?)nodes[1]!["id"]);
        Assert.Equal("split", (string?)nodes[1]!["kind"]);
        Assert.Equal("numbers", (string?)nodes[1]!["in"]![0]);
        Assert.Equal(4, (int?)nodes[1]!["range"]!["start"]!["line"]);
        var edges = graph["edges"]!.AsArray();
        Assert.Equal(5, edges.Count);
        Assert.Equal("route", (string?)edges[1]!["from"]);
        Assert.Equal("normal", (string?)edges[1]!["port"]);
        Assert.StartsWith("flowchart LR", (string?)graph["mermaid"]);
    }

    [Fact]
    public void FlowGraphByFormIndexAndWithNoFormAtThePosition()
    {
        using var client = Open("(define x 1)\n(flow a (s (flow/source xs)) (k (flow/sink println) :in s))\n(flow b (s (flow/source xs)) (k (flow/sink println) :in s))");
        var second = client.Request("lispish/flowGraph", new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["index"] = 1 })["result"]!;
        Assert.Equal("b", (string?)second["name"]);
        Assert.Null(GraphAt(client, 0, 3));
    }

    [Fact]
    public void FlowGraphByNameFollowsAFormThatHasMovedAndFallsBackToTheIndex()
    {
        using var client = Open("(flow x (s (flow/source xs)) (k (flow/sink println) :in s))\n(flow b (s (flow/source xs)) (k (flow/sink println) :in s))\n(flow x (s (flow/source xs)) (k (flow/sink println) :in s))");
        JsonNode Ask(string name, int index) => client.Request("lispish/flowGraph",
            new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["name"] = name, ["index"] = index })["result"]!;
        Assert.Equal(1, (int?)Ask("b", 0)["index"]);
        Assert.Equal(2, (int?)Ask("x", 2)["index"]);
        Assert.Equal(0, (int?)Ask("x", 1)["index"]);
        Assert.Null(Ask("gone", 0));
    }

    [Fact]
    public void ProblemsArePublishedAsDiagnosticsOnTheClause()
    {
        using var client = Open("(flow f\n  (a (flow/source xs))\n  (b (flow/sink println) :in nope))");
        var diagnostics = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray();
        var d = Assert.Single(diagnostics, x => (string?)x!["code"] == "flow-unbound-input")!;
        Assert.Equal(2, (int?)d["range"]!["start"]!["line"]);
        Assert.Equal(1, (int?)d["severity"]);
    }

    [Fact]
    public void NodeIdsAreNotReportedAsUndefinedNames()
    {
        using var client = Open("(define (classify x) x)\n" + Triage);
        var diagnostics = client.Notification("textDocument/publishDiagnostics")["diagnostics"]!.AsArray();
        Assert.DoesNotContain(diagnostics, d => (string?)d!["code"] == "undefined-symbol");
    }

    [Fact]
    public void CodeLensesOfferToShowTheGraph()
    {
        using var client = Open("(define x 1)\n" + Triage);
        var lenses = client.Request("textDocument/codeLens", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!.AsArray();
        var show = Assert.Single(lenses, l => (string?)l!["command"]?["command"] == "lispish.showFlowGraph")!;
        Assert.Equal("Show graph", (string?)show["command"]!["title"]);
        Assert.Equal(1, (int?)show["range"]!["start"]!["line"]);
        Assert.Equal(Uri, (string?)show["command"]!["arguments"]![0]);
        Assert.DoesNotContain(lenses, l => (string?)l!["command"]?["command"] == "lispish.watchFlow");
    }

    [Fact]
    public void WatchLiveIsOfferedOnlyWhenTheSettingIsOn()
    {
        using var client = new TestClient();
        client.Initialize(new JsonObject { ["flow"] = new JsonObject { ["live"] = true } });
        client.Open(Uri, Triage);
        var lenses = client.Request("textDocument/codeLens", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!.AsArray();
        Assert.Contains(lenses, l => (string?)l!["command"]?["command"] == "lispish.watchFlow");
    }

    [Fact]
    public void AMalformedPipelineStepIsReportedOnce()
    {
        var problems = One("(pipeline p (range 3) 42 (ch/sink println))").Problems;
        Assert.Single(problems, p => p.Code == "bad-step");
        var inFlow = One("(flow f (pipeline (range 3) 42 (ch/sink println)))").Problems;
        Assert.Single(inFlow, p => p.Code == "bad-step");
    }

    [Fact]
    public void AStageLikeCallAsTheSourceExpressionOfAPipelineIsJustASource()
    {
        var form = One("(pipeline p (ch/from-seq xs) (ch/map f) (ch/sink g))");
        Assert.Empty(form.Problems);
        Assert.Equal(["source", "f", "g"], Ids(form));
        Assert.Equal("source", form.Nodes[0].Kind);
    }

    [Fact]
    public void ADuplicateIdDoesNotAlsoReportTheRepeatAsUnread()
    {
        var problems = One("(flow f (a (flow/source xs)) (a (flow/map inc) :in a) (b (flow/sink println) :in a))").Problems;
        Assert.DoesNotContain(problems, p => p.Code == "unread-output");
    }

    [Fact]
    public void NavigationInsideAPipelineStepIsNotTakenByTheFlow()
    {
        using var client = Open("(define (parse x) x)\n(pipeline p xs (ch/map parse) (ch/sink println))");
        var definition = client.Request("textDocument/definition",
            new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["position"] = TestClient.Position(1, 23) })["result"]!;
        Assert.Equal(0, (int?)definition["range"]!["start"]!["line"]);
        var hover = (string)client.Request("textDocument/hover",
            new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["position"] = TestClient.Position(1, 23) })["result"]!["contents"]!["value"]!;
        Assert.DoesNotContain("consumers", hover);
    }

    [Fact]
    public void CompletionInAPipelineDoesNotOfferTheStepItself()
    {
        using var client = Open("(pipeline p\n  xs\n  (ch/map f :in ))");
        var labels = client.Request("textDocument/completion",
            new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["position"] = TestClient.Position(2, 17) })["result"]!["items"]!.AsArray()
            .Select(i => (string?)i!["label"]).ToList();
        Assert.Contains("xs", labels);
        Assert.DoesNotContain("f", labels);
    }

    [Fact]
    public void TurningWatchLiveOnAsksTheClientToRefreshItsLenses()
    {
        using var client = new TestClient();
        client.Initialize(null, lensRefresh: true);
        client.Open(Uri, Triage);
        client.Notify("workspace/didChangeConfiguration", new JsonObject
        {
            ["settings"] = new JsonObject { ["lispish"] = new JsonObject { ["flow"] = new JsonObject { ["live"] = true } } }
        });
        client.ServerRequest("workspace/codeLens/refresh");
    }

    [Fact]
    public void DefinitionOfAnInputReferenceIsTheNodeClause()
    {
        using var client = Open("(flow f\n  (a (flow/source xs))\n  (b (flow/map inc) :in a)\n  (c (flow/sink println) :in b))");
        var result = client.Request("textDocument/definition",
            new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["position"] = TestClient.Position(3, 29) })["result"]!;
        Assert.Equal(2, (int?)result["range"]!["start"]!["line"]);
        Assert.Equal(3, (int?)result["range"]!["start"]!["character"]);
    }

    [Fact]
    public void HoverOnANodeIdShowsKindInputsAndConsumers()
    {
        using var client = Open("(flow f\n  (a (flow/source xs))\n  (b (flow/map inc) :in a)\n  (c (flow/sink println) :in b))");
        var result = client.Request("textDocument/hover",
            new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["position"] = TestClient.Position(2, 3) })["result"]!;
        var value = (string)result["contents"]!["value"]!;
        Assert.Contains("map", value);
        Assert.Contains("a", value);
        Assert.Contains("c", value);
        Assert.Contains("inputs", value);
        Assert.Contains("consumers", value);
    }

    [Fact]
    public void CompletionAfterInOffersTheNodeIds()
    {
        using var client = Open("(flow f\n  (alpha (flow/source xs))\n  (beta (flow/map inc) :in al)\n  (gamma (flow/sink println) :in beta))");
        var items = client.Request("textDocument/completion",
            new JsonObject { ["textDocument"] = TestClient.Uri(Uri), ["position"] = TestClient.Position(2, 29) })["result"]!["items"]!.AsArray();
        var labels = items.Select(i => (string?)i!["label"]).ToList();
        Assert.Contains("alpha", labels);
        Assert.DoesNotContain("beta", labels);
    }

    [Fact]
    public void DocumentSymbolsListTheFlowNodes()
    {
        using var client = Open("(flow f\n  (a (flow/source xs))\n  (b (flow/sink println) :in a))");
        var symbols = client.Request("textDocument/documentSymbol", new JsonObject { ["textDocument"] = TestClient.Uri(Uri) })["result"]!.AsArray();
        var flow = Assert.Single(symbols, s => (string?)s!["name"] == "f")!;
        Assert.Equal(["a", "b"], flow["children"]!.AsArray().Select(c => (string?)c!["name"]));
    }
}
