using System.Diagnostics;

namespace Lispish;

// What flow-run.lsp tells the evaluator's flow meter: a flow when it starts, the channels of its edges once they exist, and
// the end of the flow. See FlowMetrics for why the meter is the evaluator's own.
public sealed partial class Evaluator
{
    private readonly object _flowMetricsLock = new();
    private FlowMetrics? _flowMetrics;

    // Gives no meter once the evaluator is disposed, which sets the flag before it takes the lock to dispose the meter.
    private FlowMetrics? FlowMeter()
    {
        lock (_flowMetricsLock) return _disposed ? null : _flowMetrics ??= new FlowMetrics();
    }

    // The text of a tag: a name that the graph gave. Anything else is no name, as a tag must stay small.
    private static string Word(SExprBase value) => value switch
    {
        Symbol s => s.Name,
        KeywordValue k => k.Name,
        StringValue s => s.Value,
        _ => ""
    };

    private static SExprBase Entry(MapValue map, string key) => map.Items[new KeywordValue(key)];

    private void DefineFlowMetrics()
    {
        DefineBuiltin("flow/%metrics-open!", args =>
        {
            if (args.Count != 4 || args[0] is not IntValue id || args[2] is not AtomCell status || args[3] is not VectorValue nodes)
                throw new EvalException("flow/%metrics-open! takes the id and name of a flow, its status atom and a vector of nodes", default);
            var tags = new TagList { { "flow.name", Word(args[1]) }, { "flow.id", id.Value } };
            var entries = new List<NodeEntry>();
            foreach (var item in nodes.Items)
            {
                var node = (MapValue)item;
                var state = (MapValue)Entry(node, "ns");
                var nodeTags = tags;
                nodeTags.Add("node.id", Word(Entry(node, "id")));
                nodeTags.Add("node.kind", Word(Entry(node, "kind")));
                nodeTags.Add("node.op", Word(Entry(node, "op")));
                var entry = new NodeEntry(Word(Entry(node, "id")), Word(Entry(node, "kind")), nodeTags, (int)((IntValue)Entry(node, "total")).Value, state);
                ((AtomCell)Entry(state, "timing")).Set(new DotNetObject(entry));
                entries.Add(entry);
            }

            FlowMeter()?.Open(new FlowEntry(id.Value, tags, status, [.. entries]));
            return NilValue.Instance;
        },
            signature: ["id", "name", "status", "nodes"], doc: "For flow-run: reports a running flow to the Lispish.Flows meter, with nodes a vector of maps with :id, :kind, :op, :total (workers) and :ns (the state of the node).");

        DefineBuiltin("flow/%metrics-edges!", args =>
        {
            if (args.Count != 2 || args[0] is not IntValue id || args[1] is not VectorValue edges)
                throw new EvalException("flow/%metrics-edges! takes the id of a flow and a vector of edges", default);
            var list = edges.Items.OfType<MapValue>().Where(e => Entry(e, "chan") is ChanValue)
                .Select(e => (Word(Entry(e, "from")), Word(Entry(e, "to")), (int)((IntValue)Entry(e, "idx")).Value, ((ChanValue)Entry(e, "chan")).Chan))
                .ToList();
            _flowMetrics?.Bind(id.Value, list);
            return NilValue.Instance;
        },
            signature: ["id", "edges"], doc: "For flow-run: gives the Lispish.Flows meter the channel of each edge of a flow, as maps with :from, :to, :idx and :chan.");

        DefineBuiltin("flow/%metrics-close!", args =>
        {
            if (args.Count != 1 || args[0] is not IntValue id) throw new EvalException("flow/%metrics-close! takes the id of a flow", default);
            _flowMetrics?.Close(id.Value);
            return NilValue.Instance;
        },
            signature: ["id"], doc: "For flow-run: stops reporting a flow to the Lispish.Flows meter. It does nothing if the flow is not reported.");

        DefineBuiltin("flow/%time", args => Numbers.Int(Timing(args, "flow/%time").Start()),
            signature: ["timing"], doc: "For flow-run: the start of a timed call of a node, or 0 if nothing listens to the durations.");

        DefineBuiltin("flow/%time!", args =>
        {
            if (args.Count != 2 || args[1] is not IntValue started) throw new EvalException("flow/%time! takes a timing and a start", default);
            Timing(args, "flow/%time!").Stop(started.Value);
            return NilValue.Instance;
        },
            signature: ["timing", "start"], doc: "For flow-run: records the time since start, from flow/%time, as the duration of a call of a node.");
    }

    private static NodeEntry Timing(IReadOnlyList<SExprBase> args, string name) =>
        args.Count > 0 && args[0] is DotNetObject { Value: NodeEntry entry }
            ? entry
            : throw new EvalException($"{name} takes the timing of a node", default);
}
