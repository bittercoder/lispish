#pragma warning disable xUnit1051 // These tests bound their waits with their own time limit.
using System.Diagnostics.Metrics;
using Lispish;

namespace Lispish.Tests;

/// <summary>The Lispish.Flows meter: what a running flow reports to System.Diagnostics.Metrics, read with a MeterListener.</summary>
[Collection(RunsAloneCollection.Name)]
public class FlowMetricsTests : IDisposable
{
    private readonly Evaluator _evaluator = new() { ProcessThreads = 2 };
    private readonly Collector _collector = new();

    public void Dispose()
    {
        _collector.Dispose();
        _evaluator.StopProcesses();
        _evaluator.Dispose();
    }

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private async Task<string> Run(string source) => (await _evaluator.EvalAllAsync(source).WaitAsync(Limit)).ToSyntax();

    private const string Helpers = """
        (define-async (settle! pred) (while (not (pred)) (<! (timeout 2))))
        (define (node-state fl id) (get (get (flow/%node-stats fl) id) :state))
        (define gate (promise-chan))
        (define src (chan 100))
        (define out (chan 100))
        (define (arrived n) (settle! (lambda () (= n (get (chan-info out) :in)))))
        """;

    // A source that is held open, a map, and a sink to out: nothing ends until the flow is stopped.
    private const string Linear = """
        (define g (flow linear
          (in (flow/source src))
          (m (flow/map inc) :in in)
          (snk (flow/sink out) :in m)))
        (define fl (flow/start g :name "linear"))
        """;

    // The same, with the sink waiting at a gate and one place of buffer on each edge, so that backpressure builds up.
    private const string Jammed = """
        (define g (flow jammed
          (defaults :buffer 1)
          (in (flow/source src))
          (m (flow/map inc) :in in)
          (snk (flow/sink (async-lambda (x) (<! gate) nil)) :in m)))
        (define fl (flow/start g :name "jammed"))
        (await (onto-chan! src (range 8) :keep-open))
        (await (settle! (lambda () (and (= :running (node-state fl 'snk)) (= :blocked-on-put (node-state fl 'm)) (= :blocked-on-put (node-state fl 'in))))))
        """;

    [Fact]
    public async Task Counters_match_a_deterministic_run()
    {
        await Run(Helpers + Linear + "(await (onto-chan! src (range 5) :keep-open)) (await (arrived 5))");
        var read = _collector.Observe();
        Assert.Equal(5, read.Value("lispish.flow.node.items.in", "node.id", "m"));
        Assert.Equal(5, read.Value("lispish.flow.node.items.out", "node.id", "m"));
        Assert.Equal(5, read.Value("lispish.flow.node.items.out", "node.id", "in"));
        Assert.Equal(5, read.Value("lispish.flow.node.items.in", "node.id", "snk"));
        Assert.Equal(0, read.Value("lispish.flow.node.items.dropped", "node.id", "m"));
        Assert.Equal(0, read.Value("lispish.flow.node.errors", "node.id", "m"));
        await Run("(await (flow/stop fl))");
    }

    [Fact]
    public async Task Errors_and_dropped_items_are_counted()
    {
        await Run(Helpers + """
            (define (boom-on-two x) (if (= x 2) (raise-error "two") x))
            (define g (flow skipping
              (defaults :on-error :skip)
              (in (flow/source src))
              (m (flow/map boom-on-two) :in in)
              (snk (flow/sink out) :in m)))
            (define fl (flow/start g :name "skipping"))
            (await (onto-chan! src (list 1 2 3) :keep-open))
            (await (arrived 2))
            """);
        var read = _collector.Observe();
        Assert.Equal(1, read.Value("lispish.flow.node.errors", "node.id", "m"));
        Assert.Equal(1, read.Value("lispish.flow.node.items.dropped", "node.id", "m"));
        await Run("(await (flow/stop fl))");
    }

    [Fact]
    public async Task Instruments_are_tagged_with_the_flow_the_node_and_the_edge()
    {
        await Run(Helpers + Linear);
        var read = _collector.Observe();
        var node = read.Single("lispish.flow.node.items.in", "node.id", "m");
        Assert.Equal("linear", node.Tags["flow.name"]);
        Assert.Equal("stage", node.Tags["node.kind"]);
        Assert.Equal("map", node.Tags["node.op"]);
        Assert.NotNull(node.Tags["flow.id"]);
        var edge = read.Single("lispish.flow.edge.depth", "edge.to", "m");
        Assert.Equal("in", edge.Tags["edge.from"]);
        Assert.Equal("linear", edge.Tags["flow.name"]);
        await Run("(await (flow/stop fl))");
    }

    [Fact]
    public async Task Gauges_reflect_backpressure()
    {
        await Run(Helpers + Jammed);
        var read = _collector.Observe();
        Assert.Equal(1, read.Value("lispish.flow.edge.depth", "edge.to", "snk"));
        Assert.Equal(1, read.Value("lispish.flow.edge.capacity", "edge.to", "snk"));
        Assert.True(read.Value("lispish.flow.edge.pending_puts", "edge.to", "m") > 0);
        Assert.True(read.Value("lispish.flow.edge.depth", "edge.to", "m") > 0);
        Assert.Equal(1, read.Value("lispish.flow.node.workers.busy", "node.id", "snk"));
        Assert.Equal(1, read.Value("lispish.flow.node.workers.total", "node.id", "snk"));

        await Run("(offer! gate true) (close! src)");
        await Run("(await (flow/wait fl))");
    }

    [Fact]
    public async Task The_state_gauge_names_the_state_that_inspect_reports()
    {
        await Run(Helpers + Jammed);
        var read = _collector.Observe();
        foreach (var (id, state) in new[] { ("snk", "running"), ("m", "blocked-on-put"), ("in", "blocked-on-put") })
        {
            var reading = read.Single("lispish.flow.node.state", "node.id", id);
            Assert.Equal(1, reading.Value);
            Assert.Equal(state, reading.Tags["state"]);
        }

        await Run("(offer! gate true) (close! src)");
        await Run("(await (flow/wait fl))");
    }

    [Fact]
    public async Task The_duration_of_each_item_is_recorded()
    {
        await Run(Helpers + """
            (define (slow x) (.Sleep System.Threading.Thread 20) x)
            (define g (flow timed
              (in (flow/source src))
              (m (flow/map slow) :in in)
              (snk (flow/sink out) :in m)))
            (define fl (flow/start g :name "timed"))
            (await (onto-chan! src (range 3) :keep-open))
            (await (arrived 3))
            """);
        var durations = _collector.Recorded("lispish.flow.node.duration").Where(r => (string?)r.Tags["node.id"] == "m").ToList();
        Assert.Equal(3, durations.Count);
        Assert.All(durations, d => Assert.True(d.Value >= 0.015, $"took {d.Value} s"));
        Assert.Equal("timed", durations[0].Tags["flow.name"]);
        await Run("(await (flow/stop fl))");
    }

    [Fact]
    public async Task The_running_count_goes_up_at_the_start_and_down_at_the_end()
    {
        await Run(Helpers + Linear);
        Assert.Equal(1, _collector.Recorded("lispish.flow.running").Sum(r => r.Value));
        await Run("(await (flow/stop fl))");
        Assert.Equal(0, _collector.Recorded("lispish.flow.running").Sum(r => r.Value));
    }

    [Fact]
    public async Task A_flow_that_has_ended_reports_nothing_more()
    {
        await Run(Helpers + Linear);
        Assert.NotEmpty(_collector.Observe().All);
        await Run("(await (flow/stop fl))");
        Assert.Empty(_collector.Observe().All);
    }

    [Fact]
    public async Task Two_flows_of_one_name_are_told_apart_by_their_id()
    {
        await Run(Helpers + """
            (define g (flow twin (in (flow/source src)) (snk (flow/sink out) :in in)))
            (define a (flow/start g))
            (define b (flow/start g))
            """);
        var ids = _collector.Observe().All.Where(r => r.Name == "lispish.flow.node.items.in")
            .Select(r => r.Tags["flow.id"]).Distinct().ToList();
        Assert.Equal(2, ids.Count);
        await Run("(await (flow/stop a)) (await (flow/stop b))");
    }

    [Fact]
    public async Task Nothing_is_reported_after_the_evaluator_is_disposed()
    {
        await Run(Helpers + Linear);
        Assert.NotEmpty(_collector.Observe().All);
        _evaluator.Dispose();
        Assert.Empty(_collector.Observe().All);
    }

    [Fact]
    public async Task Without_a_listener_a_flow_runs_as_before()
    {
        _collector.Dispose();
        Assert.Equal("(:completed)", await Run(Helpers + """
            (define g (flow quiet (in (flow/source (list 1 2 3))) (snk (flow/sink out :close-sink true) :in in)))
            (list (await (flow/wait (flow/start g))))
            """));
    }

    private sealed record Reading(string Name, double Value, Dictionary<string, object?> Tags);

    private sealed class Readings(List<Reading> all)
    {
        public List<Reading> All => all;

        public Reading Single(string name, string tag, string value) =>
            all.Single(r => r.Name == name && (string?)r.Tags.GetValueOrDefault(tag) == value);

        public double Value(string name, string tag, string value) => Single(name, tag, value).Value;
    }

    private sealed class Collector : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly object _gate = new();
        private List<Reading> _readings = [];
        private readonly Dictionary<string, bool> _observable = [];

        public Collector()
        {
            _listener.InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name != "Lispish.Flows") return;
                lock (_gate) _observable[instrument.Name] = instrument.IsObservable;
                l.EnableMeasurementEvents(instrument);
            };
            _listener.SetMeasurementEventCallback<long>((i, v, t, _) => Add(i, v, t));
            _listener.SetMeasurementEventCallback<int>((i, v, t, _) => Add(i, v, t));
            _listener.SetMeasurementEventCallback<double>((i, v, t, _) => Add(i, v, t));
            _listener.Start();
        }

        private void Add(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var map = new Dictionary<string, object?>();
            foreach (var (k, v) in tags) map[k] = v;
            lock (_gate) _readings.Add(new Reading(instrument.Name, value, map));
        }

        /// <summary>Asks every observable instrument for its measurements now, and gives them.</summary>
        public Readings Observe()
        {
            lock (_gate) _readings.RemoveAll(r => _observable.GetValueOrDefault(r.Name));
            _listener.RecordObservableInstruments();
            lock (_gate) return new Readings([.. _readings.Where(r => _observable.GetValueOrDefault(r.Name))]);
        }

        /// <summary>What the push instruments (the histogram and the up-down counter) have recorded so far.</summary>
        public List<Reading> Recorded(string name)
        {
            lock (_gate) return [.. _readings.Where(r => r.Name == name)];
        }

        public void Dispose() => _listener.Dispose();
    }
}
