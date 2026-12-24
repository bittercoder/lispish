#pragma warning disable xUnit1051 // These tests bound their waits with their own time limit.
using System.Diagnostics;

namespace Lispish.Tests;

/// <summary>What a flow tells a debugger: items entering nodes, nodes failing, and what it costs when nothing listens.</summary>
[Collection(RunsAloneCollection.Name)]
public class FlowDebugTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 2 };

    public void Dispose()
    {
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private async Task<string> Run(string source) => (await _evaluator.EvalAllAsync(source).WaitAsync(Limit)).ToSyntax();

    private const string Chain = """
        (define out (chan 100))
        (define g (flow chain
          (src (flow/source (list 1 2 3)))
          (dbl (flow/map (lambda (x) (* x 2))) :in src)
          (inc1 (flow/map (lambda (x) (+ x 1))) :in dbl)
          (snk (flow/sink out) :in inc1)))
        (define fl (flow/start g :name "chain"))
        (define status (await (flow/wait fl)))
        (close! out)
        (list status (await (ch/into #() out)))
        """;

    [Fact]
    public async Task Without_a_debugger_nothing_is_wanted_and_the_flow_runs()
    {
        Assert.Equal("false", await Run("(flow/%debugging?)"));
        Assert.Equal("(:completed #(3 5 7))", await Run(Chain));
    }

    [Fact]
    public async Task A_debugger_without_breakpoints_wants_nothing_and_stops_nowhere()
    {
        using var debugger = new Debugger(_evaluator);
        var stops = 0;
        debugger.Stopped += _ => { stops++; return Resume.Continue; };
        Assert.Equal("false", await Run("(flow/%debugging?)"));
        Assert.Equal("(:completed #(3 5 7))", await Run(Chain));
        Assert.Equal(0, stops);
    }

    [Fact]
    public async Task A_function_breakpoint_stops_at_each_item_entering_the_node_with_the_item_in_the_locals()
    {
        using var debugger = new Debugger(_evaluator);
        debugger.SetFlowBreakpoints([FlowBreakpoint.Named("flow:chain/dbl")!]);
        var seen = new List<string>();
        debugger.Stopped += stop =>
        {
            var top = stop.Frames[0];
            seen.Add($"{stop.Reason} {top.Name} {string.Join(",", top.Locals().Where(l => l.Name is "item" or "attempt").Select(l => $"{l.Name}={l.Value}"))}");
            return Resume.Continue;
        };
        Assert.Equal("(:completed #(3 5 7))", await Run(Chain));
        Assert.Equal(
            ["FunctionBreakpoint flow chain/dbl item=1,attempt=1", "FunctionBreakpoint flow chain/dbl item=2,attempt=1", "FunctionBreakpoint flow chain/dbl item=3,attempt=1"],
            seen);
    }

    [Fact]
    public void A_name_that_is_not_a_node_is_no_breakpoint()
    {
        Assert.Null(FlowBreakpoint.Named("main"));
        Assert.Null(FlowBreakpoint.Named("flow:orders"));
        Assert.Null(FlowBreakpoint.Named("flow:/x"));
        Assert.True(FlowBreakpoint.Named("flow:orders/validate!error")!.OnError);
        Assert.Equal("*", FlowBreakpoint.Named("flow:*/validate")!.Flow);
    }

    [Theory]
    [InlineData("2", "2")]
    [InlineData("==3", "3")]
    [InlineData(">=2", "2,3")]
    [InlineData(">1", "2,3")]
    [InlineData("<3", "1,2")]
    [InlineData("<=1", "1")]
    [InlineData("%2", "2")]
    public async Task A_hit_condition_picks_the_items_that_stop(string hits, string expected)
    {
        using var debugger = new Debugger(_evaluator);
        debugger.SetFlowBreakpoints([FlowBreakpoint.Named("flow:chain/src", null, hits)!, FlowBreakpoint.Named("flow:chain/dbl", null, hits)!]);
        var items = new List<string>();
        debugger.Stopped += stop => { items.Add(stop.Frames[0].Locals().Single(l => l.Name == "item").Value); return Resume.Continue; };
        await Run(Chain);
        Assert.Equal(expected, string.Join(",", items));
    }

    [Fact]
    public async Task A_failing_node_stops_an_error_breakpoint_with_the_exception()
    {
        using var debugger = new Debugger(_evaluator);
        debugger.SetFlowBreakpoints([FlowBreakpoint.Named("flow:*/dbl!error")!]);
        var stops = new List<Stop>();
        debugger.Stopped += stop => { stops.Add(stop); return Resume.Continue; };
        await Run("""
            (define g (flow chain
              (src (flow/source (list 1 2 3)))
              (dbl (flow/map (lambda (x) (if (= x 2) (raise-error "boom") x)) :on-error :skip) :in src)
              (snk (flow/sink (lambda (x) x)) :in dbl)))
            (await (flow/wait (flow/start g)))
            """);
        var stop = Assert.Single(stops);
        Assert.Equal(StopReason.FlowError, stop.Reason);
        Assert.Contains("boom", stop.Description);
        Assert.Contains(stop.Frames[0].Locals(), l => l.Name == "item" && l.Value == "2");
    }

    // ---- what it costs when nothing is listening

    private const string Many = """
        (define g (flow many
          (src (flow/source (range 5000)))
          (a (flow/map (lambda (x) x)) :in src)
          (b (flow/map (lambda (x) x)) :in a)
          (snk (flow/sink (lambda (x) x)) :in b)))
        (await (flow/wait (flow/start g)))
        """;

    private static async Task<double> Seconds(Evaluator evaluator)
    {
        var watch = Stopwatch.StartNew();
        // The limit is only there to end a hang. A loaded machine can take many times longer than an idle one.
        Assert.Equal(":completed", (await evaluator.EvalAllAsync(Many).WaitAsync(TimeSpan.FromMinutes(3))).ToSyntax());
        return watch.Elapsed.TotalSeconds;
    }

    [Fact]
    public async Task Attaching_a_debugger_with_no_breakpoints_costs_a_flow_next_to_nothing()
    {
        await Seconds(_evaluator); // warms up
        // The other test projects load the machine in bursts, so the two are timed in turn: a burst that
        // lasts through one run then falls on both, and the best of each is compared.
        double detached = double.MaxValue, attached = double.MaxValue;
        for (var turn = 0; turn < 3; turn++)
        {
            detached = Math.Min(detached, await Seconds(_evaluator));
            using var debugger = new Debugger(_evaluator);
            debugger.Stopped += _ => Resume.Continue;
            attached = Math.Min(attached, await Seconds(_evaluator));
        }

        // generous: it is the same work and one check of a flag for each item, and the machine is shared
        Assert.True(attached < detached * 3 + 0.5, $"detached {detached:F3}s, attached {attached:F3}s");
    }
}
