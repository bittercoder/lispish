using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Lispish;

/// <summary>
/// What the running flows of one evaluator report to System.Diagnostics.Metrics, as the meter <c>Lispish.Flows</c>.
/// </summary>
/// <remarks>
/// <para>
/// The evaluator has a meter of its own, made when its first flow starts and disposed with it, rather than one that every
/// evaluator shares: a static meter would hold each flow that was registered with it, and so the types of a collectible
/// load context, for as long as the process lasts. A listener subscribes to a meter by its name, so it sees all of them.
/// </para>
/// <para>
/// The observable instruments are called on the thread of whoever collects, which is never a process of the evaluator, so
/// they read only what is visible to C#: the atoms that flow-run.lsp keeps the counters in (an <see cref="AtomCell"/>
/// is read with a volatile read, and holds immutable values) and the channels, whose counters are safe to read from any
/// thread. They run no Lispish code. A flow is registered when it starts and removed when it ends, and an instrument that
/// nothing listens to costs the flow nothing but the clock reads of a duration, which are skipped.
/// </para>
/// </remarks>
internal sealed class FlowMetrics : IDisposable
{
    public const string MeterName = "Lispish.Flows";

    private readonly Meter _meter;
    private readonly UpDownCounter<int> _running;
    private readonly Histogram<double> _duration;
    private readonly object _lock = new();
    private ImmutableArray<FlowEntry> _flows = [];
    private bool _disposed;

    public FlowMetrics()
    {
        _meter = new Meter(MeterName, typeof(FlowMetrics).Assembly.GetName().Version?.ToString());
        _running = _meter.CreateUpDownCounter<int>("lispish.flow.running", "{flow}", "Flows that have started and not yet ended.");
        _duration = _meter.CreateHistogram<double>("lispish.flow.node.duration", "s", "The time a node's function took for one item, for each attempt.");
        Counter("lispish.flow.node.items.in", "{item}", "Items a node has taken from its inputs, or a source has pulled.", n => n.Read().In);
        Counter("lispish.flow.node.items.out", "{item}", "Items a node has put on its outputs.", n => n.Read().Out);
        Counter("lispish.flow.node.items.dropped", "{item}", "Items a node has dropped: by its policy, or by a buffer that was full.", n => n.Read().Dropped);
        Counter("lispish.flow.node.errors", "{error}", "Failed calls of a node, counting each attempt that was retried.", n => n.Read().Errors);
        Gauge("lispish.flow.node.workers.busy", "{worker}", "Workers of a node that are working on an item.", n => n.Read().Busy);
        Gauge("lispish.flow.node.workers.total", "{worker}", "Workers a node has.", n => n.Total);
        _meter.CreateObservableGauge("lispish.flow.node.state", NodeStates, "{state}",
            "1 for the state a node is in, as the state tag: idle, running, blocked-on-put, blocked-on-take, done or failed.");
        EdgeGauge("lispish.flow.edge.depth", "{item}", "Items held in the buffer of an edge.", e => e.Chan.Count);
        EdgeGauge("lispish.flow.edge.capacity", "{item}", "The size of the buffer of an edge.", e => e.Chan.Capacity);
        EdgeGauge("lispish.flow.edge.pending_puts", "{put}", "Puts waiting for room on an edge: the node that makes them is held back.", e => e.Chan.PendingPuts);
    }

    private void Counter(string name, string unit, string description, Func<NodeEntry, long> pick) =>
        _meter.CreateObservableCounter(name, () => Nodes(pick), unit, description);

    private void Gauge(string name, string unit, string description, Func<NodeEntry, int> pick) =>
        _meter.CreateObservableGauge(name, () => Nodes(n => (long)pick(n)), unit, description);

    private void EdgeGauge(string name, string unit, string description, Func<EdgeEntry, int> pick) =>
        _meter.CreateObservableGauge(name, () => Edges(pick), unit, description);

    private IEnumerable<Measurement<long>> Nodes(Func<NodeEntry, long> pick)
    {
        foreach (var flow in _flows)
            foreach (var node in flow.Nodes)
                yield return new Measurement<long>(pick(node), node.Tags);
    }

    private IEnumerable<Measurement<int>> Edges(Func<EdgeEntry, int> pick)
    {
        foreach (var flow in _flows)
            foreach (var edge in flow.Edges)
                yield return new Measurement<int>(pick(edge), edge.Tags);
    }

    private IEnumerable<Measurement<int>> NodeStates()
    {
        foreach (var flow in _flows)
            foreach (var node in flow.Nodes)
            {
                var tags = node.Tags;
                tags.Add("state", node.Read().State);
                yield return new Measurement<int>(1, tags);
            }
    }

    /// <summary>Starts reporting a flow. Each node is given its handle for timing, in the <c>:timing</c> atom of its state.</summary>
    public void Open(FlowEntry flow)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _flows = _flows.Add(flow);
        }

        foreach (var node in flow.Nodes) node.Duration = _duration;
        _running.Add(1);
    }

    /// <summary>Gives the channels of a flow's edges, which exist once its nodes have started.</summary>
    public void Bind(long id, IReadOnlyList<(string From, string To, int Input, Chan Chan)> edges)
    {
        var flow = Find(id);
        if (flow is null) return;
        flow.Bind(edges);
    }

    public void Close(long id)
    {
        lock (_lock)
        {
            var flow = Find(id);
            if (flow is null) return;
            _flows = _flows.Remove(flow);
            _running.Add(-1);
        }
    }

    private FlowEntry? Find(long id)
    {
        foreach (var flow in _flows) if (flow.Id == id) return flow;
        return null;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _flows = [];
        }

        _meter.Dispose();
    }
}

/// <summary>One running flow: its tags, its nodes and the channels of its edges.</summary>
internal sealed class FlowEntry(long id, TagList tags, AtomCell status, NodeEntry[] nodes)
{
    private EdgeEntry[] _edges = [];

    public long Id => id;
    public TagList Tags => tags;
    public NodeEntry[] Nodes => nodes;
    public EdgeEntry[] Edges => Volatile.Read(ref _edges);

    /// <summary>The state of the flow as a word: running, paused, draining, completed, stopped or failed.</summary>
    public string Status => status.Value is KeywordValue k ? k.Name : "running";

    public void Bind(IReadOnlyList<(string From, string To, int Input, Chan Chan)> edges)
    {
        var made = new EdgeEntry[edges.Count];
        for (var i = 0; i < made.Length; i++)
        {
            var (from, to, input, chan) = edges[i];
            var edgeTags = tags;
            edgeTags.Add("edge.from", from);
            edgeTags.Add("edge.to", to);
            edgeTags.Add("edge.input", input);
            made[i] = new EdgeEntry(edgeTags, from, to, chan);
        }

        foreach (var node in nodes)
        {
            node.Flow = this;
            node.Ins = [.. made.Where(e => e.To == node.Id).Select(e => e.Chan)];
            node.Outs = [.. made.Where(e => e.From == node.Id).Select(e => e.Chan)];
        }

        Volatile.Write(ref _edges, made);
    }
}

internal sealed record EdgeEntry(TagList Tags, string From, string To, Chan Chan);

/// <summary>What a node reports, read at one time.</summary>
internal readonly record struct NodeReading(long In, long Out, long Dropped, long Errors, int Busy, string State);

/// <summary>
/// One node of a running flow: the atoms its counters are in, which flow-run.lsp changes, and the channels on either side.
/// It is also the handle the node times each of its attempts with.
/// </summary>
internal sealed class NodeEntry(string id, string kind, TagList tags, int total, MapValue state)
{
    private static SExprBase Key(string name) => new KeywordValue(name);

    private static AtomCell Cell(MapValue m, string name) => (AtomCell)m.Items[Key(name)];

    private readonly AtomCell _busy = Cell(state, "busy"), _errors = Cell(state, "errors"), _pulled = Cell(state, "pulled"),
        _dropped = Cell(state, "dropped"), _ended = Cell(state, "ended"), _failed = Cell(state, "failed"),
        _waiting = Cell(state, "waiting"), _object = Cell(state, "object");

    public string Id => id;
    public int Total => total;
    public TagList Tags => tags;
    public Histogram<double>? Duration { get; set; }
    public FlowEntry? Flow { get; set; }
    public Chan[] Ins { get; set; } = [];
    public Chan[] Outs { get; set; } = [];

    private static long Number(SExprBase v) => v is IntValue i ? i.Value : 0;

    private static bool True(AtomCell c) => c.Value is BooleanValue { Value: true };

    // How many items a pub dropped because their topic had no subscriber, which it counts in an atom of its own.
    private long PubDropped() =>
        kind == "pub" && _object.Value is MapValue pub && pub.Items.TryGetValue(Key("dropped"), out var d) && d is AtomCell cell
            ? Number(cell.Value) : 0;

    public NodeReading Read()
    {
        var ins = Ins;
        var outs = Outs;
        var busy = (int)Math.Min(Number(_busy.Value), total);
        long taken = kind == "source" ? Number(_pulled.Value) : ins.Sum(c => c.TotalOut);
        long put = outs.Sum(c => c.TotalIn);
        var dropped = Number(_dropped.Value) + outs.Sum(c => c.TotalDropped) + PubDropped();
        return new NodeReading(taken, put, dropped, Number(_errors.Value), busy, State(ins, outs));
    }

    // The states that flow/inspect gives, worked out from the same facts as %frun-node-state-of.
    private string State(Chan[] ins, Chan[] outs)
    {
        var status = Flow?.Status ?? "running";
        if (True(_failed)) return "failed";
        var ended = outs.Length == 0 ? True(_ended) : outs.All(c => c.IsClosed);
        if (ended || status is "completed" or "stopped" or "failed") return "done";
        if (status == "paused") return "idle";
        if (Number(_busy.Value) > 0) return "running";
        if (outs.Any(c => c.PendingPuts > 0)) return "blocked-on-put";
        if (True(_waiting) || ins.Any(c => c.PendingTakes > 0)) return "blocked-on-take";
        return "running";
    }

    /// <summary>The start of a timed call, or 0 when nothing listens to the duration.</summary>
    public long Start() => Duration is { Enabled: true } ? Stopwatch.GetTimestamp() : 0;

    public void Stop(long started)
    {
        if (started == 0 || Duration is null) return;
        Duration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
    }
}
