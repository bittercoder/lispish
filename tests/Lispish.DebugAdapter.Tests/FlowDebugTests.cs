using System.Text.Json.Nodes;

namespace Lispish.DebugAdapter.Tests;

/// <summary>Breakpoints on the nodes of a flow, breaking on a failing node, and stepping the items of a paused flow.</summary>
public sealed partial class AdapterTests
{
    // dbl is on line 4 (its function on line 5), inc1 on line 6.
    private const string Chain = """
        (define out (chan 100))
        (define g (flow chain
          (src (flow/source (list 1 2 3)))
          (dbl (flow/map (lambda (x)
                           (* x 2))) :in src)
          (inc1 (flow/map (lambda (x) (+ x 1))) :in dbl)
          (snk (flow/sink out) :in inc1)))
        (define fl (flow/start g :name "chain"))
        (define status (await (flow/wait fl)))
        (close! out)
        (define result (await (ch/into #() out)))
        """;

    private const int DblLine = 4, Inc1Line = 6;

    private JsonNode StartChain(string program, JsonObject? launch = null, (int Line, string? Condition, string? Hits)[]? lines = null,
        (string Name, string? Condition, string? Hits)[]? functions = null)
    {
        var path = Program(program);
        _client.Request("initialize", new JsonObject { ["adapterID"] = "lispish" });
        _client.Event("initialized");
        launch ??= [];
        launch["program"] = path;
        Assert.True(_client.Request("launch", launch)["success"]!.GetValue<bool>());
        if (lines is not null)
            _client.Request("setBreakpoints", new JsonObject
            {
                ["source"] = new JsonObject { ["path"] = path },
                ["breakpoints"] = new JsonArray([..lines.Select(l => (JsonNode)new JsonObject
                {
                    ["line"] = l.Line, ["condition"] = l.Condition, ["hitCondition"] = l.Hits,
                })]),
            });
        JsonNode? answer = null;
        if (functions is not null)
            answer = _client.Request("setFunctionBreakpoints", new JsonObject
            {
                ["breakpoints"] = new JsonArray([..functions.Select(f => (JsonNode)new JsonObject
                {
                    ["name"] = f.Name, ["condition"] = f.Condition, ["hitCondition"] = f.Hits,
                })]),
            });
        _client.Request("configurationDone");
        return answer ?? new JsonObject();
    }

    private string Eval(string expression) =>
        _client.Request("evaluate", new JsonObject { ["expression"] = expression })["body"]!["result"]!.GetValue<string>();

    // Takes the breakpoints off, and lets the program run to its end.
    private void ReleaseAll()
    {
        _client.Request("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = ProgramPath }, ["breakpoints"] = new JsonArray(),
        });
        _client.Request("setFunctionBreakpoints", new JsonObject { ["breakpoints"] = new JsonArray() });
        Finish();
    }

    private string ProgramPath => Path.Combine(_folder, "program.lsp");

    // The locals of the top frame, by name.
    private Dictionary<string, string> TopLocals()
    {
        var frame = Top()["id"]!.GetValue<int>();
        var scopes = _client.Request("scopes", new JsonObject { ["frameId"] = frame })["body"]!["scopes"]!.AsArray();
        var locals = scopes.Single(s => s!["name"]!.GetValue<string>() == "Locals")!["variablesReference"]!.GetValue<int>();
        return Variables(locals).ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]!.GetValue<string>());
    }

    private string StopItem(string reason)
    {
        var stopped = _client.Event("stopped")["body"]!;
        Assert.Equal(reason, stopped["reason"]!.GetValue<string>());
        return TopLocals()["item"];
    }

    [Fact]
    public void ABreakpointOnTheLineOfANodeStopsAtEachItemEnteringIt()
    {
        StartChain(Chain, null, lines: [(DblLine, null, null)]);
        Assert.Equal("1", StopItem("breakpoint"));
        _client.Request("continue");
        Assert.Equal("2", StopItem("breakpoint"));
        _client.Request("continue");
        Assert.Equal("3", StopItem("breakpoint"));
        _client.Request("continue");
        _client.Event("terminated");
        Assert.Equal("#(3 5 7)", Eval("result"));
        Assert.Equal(":completed", Eval("status"));
    }

    [Fact]
    public void ThePlainBreakpointOfANodeLineDoesNotStopWhereTheFlowIsDefined()
    {
        // the first stop is the first item, not the line being evaluated as the flow form is
        StartChain(Chain, null, lines: [(Inc1Line, null, null)]);
        var stopped = _client.Event("stopped")["body"]!;
        Assert.Equal("breakpoint", stopped["reason"]!.GetValue<string>());
        Assert.Equal("chain", TopFrameName()["flowName"]);
        _client.Request("continue");
        _client.Event("stopped");
        _client.Request("continue");
        _client.Event("stopped");
        _client.Request("continue");
        _client.Event("terminated");
    }

    private Dictionary<string, string> TopFrameName()
    {
        var name = Top()["name"]!.GetValue<string>();
        Assert.StartsWith("flow ", name);
        var rest = name["flow ".Length..].Split('/');
        return new() { ["flowName"] = rest[0], ["node"] = rest[1] };
    }

    [Fact]
    public void AStopInANodeShowsASyntheticFrameWithTheItemTheAttemptAndTheStats()
    {
        StartChain(Chain, null, lines: [(DblLine, null, null)]);
        var stopped = _client.Event("stopped")["body"]!;
        Assert.False(stopped["allThreadsStopped"]!.GetValue<bool>()); // the flow's other nodes go on
        Assert.True(stopped["threadId"]!.GetValue<int>() >= 1);
        var top = Top();
        Assert.Equal("flow chain/dbl", top["name"]!.GetValue<string>());
        Assert.Equal(DblLine, top["line"]!.GetValue<int>());
        Assert.Equal(ProgramPath, top["source"]!["path"]!.GetValue<string>());
        var locals = TopLocals();
        Assert.Equal("1", locals["item"]);
        Assert.Equal("1", locals["attempt"]);
        Assert.Contains(":state", locals["stats"]);
        Assert.Equal("\"dbl\"", locals["node"]);

        // the node is evaluated in too: the item is what a condition sees
        var frame = Top()["id"]!.GetValue<int>();
        var answer = _client.Request("evaluate", new JsonObject { ["expression"] = "(+ item 100)", ["frameId"] = frame });
        Assert.Equal("101", answer["body"]!["result"]!.GetValue<string>());
        ReleaseAll();
    }

    [Fact]
    public void AFunctionBreakpointNamedForTheNodeStopsWhenAnItemEntersIt()
    {
        var verified = StartChain(Chain, null, functions: [("flow:chain/inc1", null, null)]);
        Assert.True(verified["body"]!["breakpoints"]![0]!["verified"]!.GetValue<bool>());
        Assert.Equal("2", StopItem("function breakpoint"));
        Assert.Equal("flow chain/inc1", Top()["name"]!.GetValue<string>());
        ReleaseAll();
    }

    [Fact]
    public void AConditionSeesTheItem()
    {
        StartChain(Chain, null, functions: [("flow:chain/inc1", "(> item 4)", null)]);
        Assert.Equal("6", StopItem("function breakpoint"));
        _client.Request("continue");
        _client.Event("terminated");
        Assert.Equal("#(3 5 7)", Eval("result"));
    }

    [Fact]
    public void AConditionOnALineBreakpointOfANode()
    {
        StartChain(Chain, null, lines: [(Inc1Line, "(> item 2)", null)]);
        Assert.Equal("4", StopItem("breakpoint"));
        _client.Request("continue");
        Assert.Equal("6", StopItem("breakpoint"));
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Theory]
    [InlineData("(= itme 1)", null, "The breakpoint condition (= itme 1) failed: Unbound symbol: itme")]
    [InlineData("(= item", null, "The breakpoint condition (= item failed: ")]
    [InlineData(null, "every", "The hit count every is not one: write a number, or ==, >, >=, <, <= or % before one")]
    public void ABreakpointThatCannotBeTestedStopsOnceAndSaysWhy(string? condition, string? hits, string said)
    {
        StartChain(Chain, null, functions: [("flow:chain/inc1", condition, hits)]);
        var stopped = _client.Event("stopped")["body"]!;
        Assert.StartsWith(said, stopped["description"]!.GetValue<string>());
        _client.Request("continue");
        _client.Event("terminated"); // and not stopped again for the other two items
        Assert.Equal("#(3 5 7)", Eval("result"));
    }

    [Theory]
    [InlineData("(= item", null)]
    [InlineData(null, "every")]
    public void ABreakpointThatCannotBeReadIsNotVerified(string? condition, string? hits)
    {
        var answer = StartChain(Chain, null, functions: [("flow:chain/inc1", condition, hits)]);
        var breakpoint = answer["body"]!["breakpoints"]![0]!;
        Assert.False(breakpoint["verified"]!.GetValue<bool>());
        Assert.NotEmpty(breakpoint["message"]!.GetValue<string>());
        ReleaseAll();
    }

    [Fact]
    public void AConditionOnAnOrdinaryLineIsNotVerified()
    {
        var path = Program(Chain);
        _client.Request("initialize", new JsonObject { ["adapterID"] = "lispish" });
        var answer = _client.Request("setBreakpoints", new JsonObject
        {
            ["source"] = new JsonObject { ["path"] = path },
            ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 1, ["condition"] = "true" }, new JsonObject { ["line"] = Inc1Line, ["condition"] = "true" }),
        });
        var verified = answer["body"]!["breakpoints"]!.AsArray().Select(b => b!["verified"]!.GetValue<bool>());
        Assert.Equal([false, true], verified);
    }

    [Fact]
    public void AHitCountStopsOnTheItemOfThatCount()
    {
        StartChain(Chain, null, functions: [("flow:chain/dbl", null, "2")]);
        Assert.Equal("2", StopItem("function breakpoint"));
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void AHitCountCountsOnlyTheItemsThatPassTheCondition()
    {
        StartChain(Chain, null, functions: [("flow:chain/dbl", "(> item 1)", "2")]);
        Assert.Equal("3", StopItem("function breakpoint"));
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void ANameThatIsNotANodeBreakpointIsNotVerified()
    {
        var answer = StartChain(Chain, null, functions: [("nope", null, null)]);
        Assert.False(answer["body"]!["breakpoints"]![0]!["verified"]!.GetValue<bool>());
        _client.Event("terminated");
    }

    [Fact]
    public void ABreakpointOnANodeOfAnotherFlowDoesNotStop()
    {
        StartChain(Chain, null, functions: [("flow:other/dbl", null, null)]);
        _client.Event("terminated");
    }

    [Fact]
    public void SteppingInFromANodeBreakpointStopsInTheNodesFunction()
    {
        StartChain(Chain, null, lines: [(DblLine, null, null)]);
        _client.Event("stopped");
        _client.Request("stepIn");
        var stopped = _client.Event("stopped")["body"]!;
        Assert.Equal("step", stopped["reason"]!.GetValue<string>());
        Assert.Equal(5, Top()["line"]!.GetValue<int>());
        Assert.Equal("1", TopLocals()["x"]);
        _client.Request("continue");
        _client.Event("stopped");
        _client.Request("continue");
        _client.Event("stopped");
        _client.Request("continue");
        _client.Event("terminated");
    }

    // ---- breaking on a failing node

    private const string Failing = """
        (define out (chan 100))
        (define g (flow chain
          (src (flow/source (list 1 2 3)))
          (dbl (flow/map (lambda (x) (if (= x 2) (raise-error "boom") (* x 2))) :on-error :skip) :in src)
          (snk (flow/sink out) :in dbl)))
        (define fl (flow/start g :name "chain"))
        (define status (await (flow/wait fl)))
        """;

    [Fact]
    public void AnErrorBreakpointStopsAtTheFailingItemWithTheException()
    {
        StartChain(Failing, null, functions: [("flow:chain/dbl!error", null, null)]);
        var stopped = _client.Event("stopped")["body"]!;
        Assert.Equal("exception", stopped["reason"]!.GetValue<string>());
        Assert.Contains("boom", stopped["text"]!.GetValue<string>());
        Assert.Equal("flow chain/dbl", Top()["name"]!.GetValue<string>());
        var locals = TopLocals();
        Assert.Equal("2", locals["item"]);
        Assert.Contains("boom", locals["message"]);
        ReleaseAll();
    }

    [Fact]
    public void BreakOnFlowErrorIsALaunchSettingForEveryNode()
    {
        StartChain(Failing, new JsonObject { ["breakOnFlowError"] = true });
        Assert.Equal("exception", _client.Event("stopped")["body"]!["reason"]!.GetValue<string>());
        Assert.Equal("2", TopLocals()["item"]);
        ReleaseAll();
    }

    [Fact]
    public void WithoutAnErrorBreakpointAFailingNodeDoesNotStop()
    {
        StartChain(Failing, null, functions: [("flow:chain/dbl", "(> item 100)", null)]);
        _client.Event("terminated");
    }

    // ---- stepping items

    private const string Steppable = """
        (define src (chan 10))
        (define log (atom '()))
        (define ready (atom false))
        (define g (flow chain
          (in (flow/source src))
          (dbl (flow/map (lambda (x) (swap! log append (list "dbl" x)) (* x 2))) :in in)
          (inc1 (flow/map (lambda (x) (swap! log append (list "inc1" x)) (+ x 1))) :in dbl)
          (snk (flow/sink (lambda (x) (swap! log append (list "snk" x)))) :in inc1)))
        (define fl (flow/start g :name "chain"))
        (flow/pause fl)
        (reset! ready true)
        (await (onto-chan! src (list 1 2) :keep-open))
        (close! src)
        (define status (await (flow/wait fl)))
        """;

    private long PausedFlow()
    {
        while (true)
        {
            var response = _client.Request("evaluate", new JsonObject { ["expression"] = "(deref ready)" });
            if (response["success"]!.GetValue<bool>() && response["body"]!["result"]!.GetValue<string>() == "true") break;
            Thread.Sleep(5);
        }
        return Body("lispish/flows")["flows"]![0]!["id"]!.GetValue<long>();
    }

    private JsonNode Step(long id, string mode)
    {
        Body("lispish/flowStep", new JsonObject { ["id"] = id, ["mode"] = mode });
        return _client.Event("lispish/flowStepped")["body"]!;
    }

    private static string Landing(JsonNode stepped) =>
        $"{stepped["from"]}>{stepped["node"]?.ToString() ?? "end"}:{stepped["itemSummary"]}";

    [Fact]
    public void StepByNodeAdvancesOneItemOneNodeAndReportsWhereItIsNow()
    {
        StartChain(Steppable);
        var id = PausedFlow();
        var seen = new List<string>();
        for (var i = 0; i < 8; i++) seen.Add(Landing(Step(id, "node")));
        Assert.Equal(
            ["in>dbl:1", "dbl>inc1:2", "inc1>snk:3", "snk>end:3", "in>dbl:2", "dbl>inc1:4", "inc1>snk:5", "snk>end:5"], seen);
        Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "resume" });
        _client.Event("terminated");
        // each function ran in exactly the order the steps allowed it, and the flow ended on resume
        Assert.Equal("(\"dbl\" 1 \"inc1\" 2 \"snk\" 3 \"dbl\" 2 \"inc1\" 4 \"snk\" 5)", Eval("(deref log)"));
        Assert.Equal(":completed", Eval("status"));
    }

    [Fact]
    public void AStepRunsNothingBeyondTheNodeItIsStoppedAt()
    {
        StartChain(Steppable);
        var id = PausedFlow();
        Step(id, "node"); // in -> dbl: dbl has not run
        Thread.Sleep(100);
        Assert.Equal("()", Eval("(deref log)"));
        Step(id, "node");
        Assert.Equal("(\"dbl\" 1)", Eval("(deref log)"));
        Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "resume" });
        _client.Event("terminated");
    }

    [Fact]
    public void StepByItemFollowsTheItemToTheEndOfItsPath()
    {
        StartChain(Steppable);
        var id = PausedFlow();
        var first = Step(id, "item");
        Assert.Null(first["node"]);
        Assert.Equal("snk", first["from"]!.GetValue<string>());
        Assert.Equal(["in", "dbl", "inc1", "snk"], first["path"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal("3", first["itemSummary"]!.GetValue<string>());
        // item 2 has not moved
        Assert.Equal("(\"dbl\" 1 \"inc1\" 2 \"snk\" 3)", Eval("(deref log)"));
        var second = Step(id, "item");
        Assert.Equal("5", second["itemSummary"]!.GetValue<string>());
        Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "resume" });
        _client.Event("terminated");
    }

    [Fact]
    public void AFlowThatIsNotPausedCannotBeStepped()
    {
        StartChain(Steppable);
        var id = PausedFlow();
        Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "resume" });
        var response = _client.Request("lispish/flowStep", new JsonObject { ["id"] = id, ["mode"] = "node" });
        Assert.False(response["success"]!.GetValue<bool>());
        Assert.Contains("paused", response["message"]!.GetValue<string>());
        _client.Event("terminated");
    }

    [Fact]
    public void ABadModeIsAnError()
    {
        StartChain(Steppable);
        var id = PausedFlow();
        var response = _client.Request("lispish/flowStep", new JsonObject { ["id"] = id, ["mode"] = "sideways" });
        Assert.False(response["success"]!.GetValue<bool>());
        Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "resume" });
        _client.Event("terminated");
    }

    private const string Parallel = """
        (define src (chan 10))
        (define live (atom 0))
        (define log (atom '()))
        (define ready (atom false))
        (define peak (atom 0))
        (define g (flow par
          (in (flow/source src))
          (w (flow/map (async-lambda (x)
                         (swap! live inc)
                         (swap! peak (lambda (p) (max p (deref live))))
                         (<! (timeout 20))
                         (swap! live dec)
                         (* x 10))
                       :parallel 3) :in in)
          (snk (flow/sink (lambda (x) (swap! log append (list "got" x)))) :in w)))
        (define fl (flow/start g :name "par"))
        (flow/pause fl)
        (reset! ready true)
        (await (onto-chan! src (list 1 2 3) :keep-open))
        (close! src)
        (define status (await (flow/wait fl)))
        """;

    [Fact]
    public void AParallelStageAdmitsOneItemAtATimeWhileItIsStepped()
    {
        StartChain(Parallel);
        var id = PausedFlow();
        var ended = new List<string>();
        for (var i = 0; i < 3; i++) ended.Add(Step(id, "item")["itemSummary"]!.GetValue<string>());
        Assert.Equal(["10", "20", "30"], ended);
        Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "resume" });
        _client.Event("terminated");
        Assert.Equal("1", Eval("(deref peak)"));
        Assert.Equal("(\"got\" 10 \"got\" 20 \"got\" 30)", Eval("(deref log)"));
    }

    [Fact]
    public void ResumingAParallelStageLetsItsWorkersGoAgain()
    {
        StartChain(Parallel);
        var id = PausedFlow();
        Step(id, "node");
        Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "resume" });
        _client.Event("terminated");
        Assert.Equal(":completed", Eval("status"));
    }
}
