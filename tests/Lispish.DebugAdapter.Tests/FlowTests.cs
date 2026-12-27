using System.Text.Json.Nodes;

namespace Lispish.DebugAdapter.Tests;

/// <summary>A running flow, as the debugger shows it: the Flows scope and the lispish/ requests and event.</summary>
public sealed partial class AdapterTests
{
    // A flow of a source, a map and a sink that waits at a gate, so that its state is held still: the sink is working on
    // the first item, and the stages behind it are full. The breakpoint is the println, line 13.
    private const string Jammed = """
        (define-async (settle! pred) (while (not (pred)) (<! (timeout 2))))
        (define (state-of id) (get (get (flow/%node-stats fl) id) :state))
        (define gate (promise-chan))
        (define src (chan 100))
        (define g (flow gated
          (defaults :buffer 1)
          (in (flow/source src))
          (map-1 (flow/map inc) :in in)
          (snk (flow/sink (async-lambda (x) (<! gate) nil)) :in map-1)))
        (define fl (flow/start g :name "demo"))
        (await (onto-chan! src (range 8) :keep-open))
        (await (settle! (lambda () (and (= :running (state-of 'snk)) (= :blocked-on-put (state-of 'map-1)) (= :blocked-on-put (state-of 'in))))))
        (println "jammed")
        (close! gate)
        (close! src)
        (println (await (flow/wait fl)))
        """;

    private const int JammedLine = 13;

    private JsonNode Stopped(JsonObject? launch = null)
    {
        var path = Program(Jammed);
        Start(path, launch, (path, [JammedLine]));
        return _client.Event("stopped");
    }

    private JsonArray Variables(int reference) =>
        _client.Request("variables", new JsonObject { ["variablesReference"] = reference })["body"]!["variables"]!.AsArray();

    private int FlowsScope()
    {
        var frame = Top()["id"]!.GetValue<int>();
        var scopes = _client.Request("scopes", new JsonObject { ["frameId"] = frame })["body"]!["scopes"]!.AsArray();
        return scopes.Single(s => s!["name"]!.GetValue<string>() == "Flows")!["variablesReference"]!.GetValue<int>();
    }

    private static JsonNode Named(JsonArray variables, string name) =>
        variables.Single(v => v!["name"]!.GetValue<string>() == name)!;

    [Fact]
    public void TheFlowsScopeCallsTheLanguagesFunctionsWhateverTheProgramDefines()
    {
        var path = Program(Jammed.Replace(
            "(define gate (promise-chan))",
            "(define gate (promise-chan)) (define (flow/registered) (list)) (define (flow/inspect fl) nil)"));
        Start(path, null, (path, [JammedLine]));
        _client.Event("stopped");

        Assert.Equal("demo (running)", Assert.Single(Variables(FlowsScope()))!["name"]!.GetValue<string>());
        Finish();
    }

    private JsonNode Body(string command, JsonObject? arguments = null)
    {
        var response = _client.Request(command, arguments);
        Assert.True(response["success"]!.GetValue<bool>(), response["message"]?.GetValue<string>());
        return response["body"]!;
    }

    private void Finish()
    {
        _client.Request("continue");
        _client.Event("terminated");
    }

    [Fact]
    public void TheFlowsScopeShowsARunningFlowWithItsNodesAndEdges()
    {
        Stopped();
        var flows = Variables(FlowsScope());
        var flow = Assert.Single(flows)!;
        Assert.Equal("demo (running)", flow["name"]!.GetValue<string>());

        var parts = Variables(flow["variablesReference"]!.GetValue<int>());
        var nodes = Variables(Named(parts, "nodes")["variablesReference"]!.GetValue<int>());
        Assert.Equal(["in", "map-1", "snk"], nodes.Select(n => n!["name"]!.GetValue<string>()));
        Assert.Contains("running · 1/1 workers", Named(nodes, "snk")["value"]!.GetValue<string>());
        Assert.StartsWith("blocked-on-put", Named(nodes, "map-1")["value"]!.GetValue<string>());
        Assert.Matches(@"in \d+ out \d+", Named(nodes, "map-1")["value"]!.GetValue<string>());

        var detail = Variables(Named(nodes, "snk")["variablesReference"]!.GetValue<int>());
        Assert.Equal("running", Named(detail, "state")["value"]!.GetValue<string>());
        Assert.Contains(detail, v => v!["name"]!.GetValue<string>() == "rate");

        var edges = Variables(Named(parts, "edges")["variablesReference"]!.GetValue<int>());
        Assert.Equal(["in -> map-1", "map-1 -> snk"], edges.Select(e => e!["name"]!.GetValue<string>()));
        Assert.Matches(@"^\d+/1 ▲\d+ waiting$", Named(edges, "in -> map-1")["value"]!.GetValue<string>());
        Finish();
    }

    [Fact]
    public void TheFlowsScopeIsOfferedWhereThereIsNoFrame()
    {
        Stopped();
        var scopes = Body("scopes")["scopes"]!.AsArray();
        Assert.Equal(["Flows"], scopes.Select(s => s!["name"]!.GetValue<string>()));
        Finish();
    }

    [Fact]
    public void FlowsListsTheRunningFlows()
    {
        Stopped();
        var flows = Body("lispish/flows")["flows"]!.AsArray();
        var flow = Assert.Single(flows)!;
        Assert.Equal("demo", flow["name"]!.GetValue<string>());
        Assert.Equal("running", flow["status"]!.GetValue<string>());
        Assert.Equal(3, flow["nodes"]!.GetValue<int>());
        Assert.True(flow["id"]!.GetValue<long>() > 0);
        Finish();
    }

    [Fact]
    public void FlowGraphGivesTheDiagramOfTheFlowAsItIsNow()
    {
        Stopped();
        var id = Body("lispish/flows")["flows"]![0]!["id"]!.GetValue<long>();
        var graph = Body("lispish/flowGraph", new JsonObject { ["id"] = id });
        Assert.Equal("demo", graph["name"]!.GetValue<string>());
        Assert.StartsWith("flowchart LR", graph["mermaid"]!.GetValue<string>());
        Assert.Contains("blocked", graph["mermaid"]!.GetValue<string>());
        Assert.Equal("n_snk", graph["mermaidIds"]!["snk"]!.GetValue<string>());
        Assert.NotNull(graph["mermaidIds"]!["map-1"]);
        var nodes = graph["nodes"]!.AsArray();
        Assert.Equal(["in", "map-1", "snk"], nodes.Select(n => n!["id"]!.GetValue<string>()));
        Assert.EndsWith(":7", nodes[0]!["loc"]!.GetValue<string>());
        Finish();
    }

    [Fact]
    public void TheDiagramIsSentWholeHoweverLongItIs()
    {
        Stopped();
        var id = Body("lispish/flows")["flows"]![0]!["id"]!.GetValue<long>();
        var mermaid = Body("lispish/flowGraph", new JsonObject { ["id"] = id })["mermaid"]!.GetValue<string>();
        Assert.True(mermaid.Length > 300, mermaid);
        Assert.DoesNotContain("…", mermaid);
        Finish();
    }

    // A flow whose one item is long, and is refused with a long message by a stage with a long name. Line 6 is the
    // println, by which time the flow has ended.
    private static readonly string LongName = new('n', 320);

    private static readonly string RefusingFlow = $$"""
        (define long (new System.String #\x 400))
        (define (refuse x) (raise-error (str "refused " x)))
        (define g (flow f (in (flow/source (list long))) ({{LongName}} (flow/sink refuse :on-error :skip) :in in)))
        (define fl (flow/start g))
        (await (flow/wait fl))
        (println "ended")
        """;

    [Fact]
    public void WhatTheLivePanelShowsIsSentWhole_ButTheProgramsItemIsCut()
    {
        var path = Program(RefusingFlow);
        Start(path, new JsonObject { ["flowStateIntervalMs"] = 20 }, (path, [6]));
        _client.Event("stopped");
        var id = Body("lispish/flows")["flows"]![0]!["id"]!.GetValue<long>();
        var graph = Body("lispish/flowGraph", new JsonObject { ["id"] = id });
        Assert.Contains(graph["nodes"]!.AsArray(), n => n!["label"]!.GetValue<string>() == LongName);

        var state = _client.Event("lispish/flowState")["body"]!;
        while (!state["final"]!.GetValue<bool>()) state = _client.Event("lispish/flowState")["body"]!;
        var error = state["nodes"]![LongName]!["lastError"]!;
        Assert.Contains("refused " + new string('x', 400), error["message"]!.GetValue<string>());
        Assert.Equal(new string('x', 300) + "…", error["item"]!.GetValue<string>());
        Finish();
    }

    [Fact]
    public void AnUnknownFlowIsAnError()
    {
        Stopped();
        var response = _client.Request("lispish/flowGraph", new JsonObject { ["id"] = 999 });
        Assert.False(response["success"]!.GetValue<bool>());
        Finish();
    }

    [Fact]
    public void AFlowCanBePausedAndResumedWhileTheProgramIsStopped()
    {
        Stopped();
        var id = Body("lispish/flows")["flows"]![0]!["id"]!.GetValue<long>();
        Assert.Equal("paused", Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "pause" })["status"]!.GetValue<string>());
        Assert.Equal("paused", Body("lispish/flows")["flows"]![0]!["status"]!.GetValue<string>());
        Assert.Equal("demo (paused)", Variables(FlowsScope())[0]!["name"]!.GetValue<string>());
        Assert.Equal("running", Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "resume" })["status"]!.GetValue<string>());
        Finish();
    }

    [Fact]
    public void AFlowThatIsStoppedWhileTheProgramIsStoppedEndsOnceTheProgramGoesOn()
    {
        Stopped(new JsonObject { ["flowStateIntervalMs"] = 20 });
        var id = Body("lispish/flows")["flows"]![0]!["id"]!.GetValue<long>();
        Body("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "stop" });
        Finish();
        var last = LastFlowState();
        Assert.True(last["final"]!.GetValue<bool>());
        Assert.Equal("stopped", last["status"]!.GetValue<string>());
        Assert.Equal("stopped", Body("lispish/flows")["flows"]![0]!["status"]!.GetValue<string>());
    }

    [Fact]
    public void AnUnknownActionIsAnError()
    {
        Stopped();
        var id = Body("lispish/flows")["flows"]![0]!["id"]!.GetValue<long>();
        var response = _client.Request("lispish/flowControl", new JsonObject { ["id"] = id, ["action"] = "explode" });
        Assert.False(response["success"]!.GetValue<bool>());
        Finish();
    }

    private JsonNode LastFlowState()
    {
        _client.Request("threads"); // what was sent before the answer has been read
        return _client.Events("lispish/flowState")[^1]["body"]!;
    }

    [Fact]
    public void FlowStateIsSentOnceWhileNothingChanges_AndFinallyWhenTheFlowEnds()
    {
        Stopped(new JsonObject { ["flowStateIntervalMs"] = 20 });
        var sentBeforeStopping = _client.Events("lispish/flowState").Count;
        var taken = 1;
        var first = _client.Event("lispish/flowState")["body"]!;
        // The states it went through to get here, which are those the program waited for before it stopped.
        while (first["nodes"]!["snk"]!["state"]!.GetValue<string>() != "running"
               || first["nodes"]!["map-1"]!["state"]!.GetValue<string>() != "blocked-on-put"
               || first["nodes"]!["in"]!["state"]!.GetValue<string>() != "blocked-on-put")
        {
            first = _client.Event("lispish/flowState")["body"]!;
            taken++;
        }
        Assert.Equal("demo", first["name"]!.GetValue<string>());
        Assert.Equal("running", first["status"]!.GetValue<string>());
        Assert.False(first["final"]!.GetValue<bool>());
        Assert.Equal(2, first["edges"]!.AsArray().Count);
        Assert.Null(first["graph"]); // the graph is the flowGraph request's

        Thread.Sleep(300); // many intervals, with the program stopped and the state held still
        _client.Request("threads");
        // Two can follow the stop: a sample that was being taken as the program stopped, which may have some counters
        // from before the last item moved, and then one of the state that is now held.
        var sentSinceStopping = taken + _client.Events("lispish/flowState").Count - sentBeforeStopping;
        Assert.InRange(sentSinceStopping, int.MinValue, 2);

        Finish();
        var last = LastFlowState();
        Assert.True(last["final"]!.GetValue<bool>());
        Assert.Equal("completed", last["status"]!.GetValue<string>());
        Assert.Single(_client.Events("lispish/flowState"), e => e["body"]!["final"]!.GetValue<bool>());
    }

    [Fact]
    public void AFlowThatHasEndedIsListedAsEnded_AndToldOfOnce()
    {
        Stopped(new JsonObject { ["flowStateIntervalMs"] = 20 });
        Finish();
        Assert.Equal("completed", Body("lispish/flows")["flows"]![0]!["status"]!.GetValue<string>());
        Thread.Sleep(100);
        _client.Request("threads");
        Assert.Single(_client.Events("lispish/flowState"), e => e["body"]!["final"]!.GetValue<bool>());
    }

    [Fact]
    public void AFlowRequestBeforeThereIsAProgramSaysSo()
    {
        var response = _client.Request("lispish/flowControl", new JsonObject { ["id"] = 1, ["action"] = "stop" });
        Assert.False(response["success"]!.GetValue<bool>());
        Assert.Contains("no program", response["message"]!.GetValue<string>());
    }
}
