using System.Globalization;
using System.Text.Json.Nodes;

namespace Lispish.DebugAdapter;

// Running flows (flow/start) as the debugger shows them: the Flows scope, the lispish/flows, lispish/flowGraph and
// lispish/flowControl requests, and the lispish/flowState event.
//
// Everything here reads a flow through flow/inspect, which only reads atoms and the state of channels. It is called on
// the adapter's own threads, not on the program's, so it works while the program is stopped, as evaluate does. What a
// stopped program cannot do is run the flow: the program's thread holds the scheduler, so a flow's workers do not advance
// until it goes on. A control request changes the flow's state at once, and the flow acts on it when the program goes on.
internal sealed partial class Adapter
{
    private const int DefaultFlowStateIntervalMs = 250;
    private FlowWatcher? _watcher;

    // The flows of the program, those running and the last that ended, as flow/registered gives them.
    private IReadOnlyList<SExprBase> RegisteredFlows() =>
        _evaluator is null ? [] : Debugger.Quietly(() => CallGlobal("flow/registered")) is IEnumerable<SExprBase> flows ? [..flows] : [];

    // Calls a function of the flow library, which is the language's whatever the program being debugged defines.
    private SExprBase CallGlobal(string name, params SExprBase[] arguments) =>
        _evaluator!.Call(_evaluator.LanguageValue(name)!, arguments);

    // Whether there is a flow to show. A flow library that fails is not allowed to take the other scopes with it.
    private bool HasFlows()
    {
        try
        {
            return RegisteredFlows().Count > 0;
        }
        catch (EvalException)
        {
            return false;
        }
    }

    private SExprBase Snapshot(SExprBase flow) =>
        Debugger.Quietly(() => CallGlobal("flow/inspect", flow));

    private static SExprBase? Field(SExprBase? map, string key) =>
        map is MapValue m && m.Items.TryGetValue(new KeywordValue(key), out var v) ? v : null;

    private static string Word(SExprBase? value) => value switch
    {
        KeywordValue k => k.Name,
        Symbol s => s.Name,
        StringValue s => s.Value,
        null => "",
        _ => value.ToSyntax(),
    };

    private static long IdOf(SExprBase flow) => Field(flow, "id") is IntValue i ? i.Value : 0;

    private SExprBase FlowById(JsonObject a)
    {
        if (_evaluator is null) throw new InvalidOperationException("There is no program running");
        var id = a["id"]?.GetValue<long>() ?? throw new ArgumentException("This request needs the id of a flow");
        return Debugger.Quietly(() => CallGlobal("flow/find", new IntValue(id))) is var found and not NilValue
            ? found
            : throw new InvalidOperationException($"There is no flow with the id {id}");
    }

    // ---- the Flows scope

    private JsonArray FlowVariables()
    {
        var variables = new JsonArray();
        foreach (var flow in RegisteredFlows())
        {
            var snapshot = Snapshot(flow);
            var why = Debugger.Quietly(() => CallGlobal("flow/why-stuck", snapshot));
            var nodes = Field(snapshot, "nodes") as MapValue;
            var summary = $"{nodes?.Count ?? 0} nodes";
            if (Field(why, "stuck?") is BooleanValue { Value: true }) summary += $" · {Word(Field(why, "explanation"))}";
            variables.Add(new JsonObject
            {
                ["name"] = $"{Word(Field(snapshot, "name"))} ({Word(Field(snapshot, "status"))})",
                ["value"] = summary, ["type"] = "flow",
                ["variablesReference"] = Raw(() => FlowParts(snapshot, why)),
            });
        }
        return variables;
    }

    private JsonArray FlowParts(SExprBase snapshot, SExprBase why)
    {
        var parts = new JsonArray();
        parts.Add(Plain("id", Field(snapshot, "id")));
        parts.Add(Plain("status", Field(snapshot, "status")));
        var order = Field(snapshot, "order") is VectorValue o ? o.Items.Select(Word).ToList() : [];
        var nodes = ((MapValue)Field(snapshot, "nodes")!).Items.ToDictionary(p => Word(p.Key), p => p.Value);
        parts.Add(new JsonObject
        {
            ["name"] = "nodes", ["value"] = $"{order.Count}", ["type"] = "nodes",
            ["variablesReference"] = Raw(() => [..order.Where(nodes.ContainsKey).Select(id => NodeVariable(id, nodes[id]))]),
        });
        var edges = Field(snapshot, "edges") is VectorValue e ? e.Items : [];
        parts.Add(new JsonObject
        {
            ["name"] = "edges", ["value"] = $"{edges.Length}", ["type"] = "edges",
            ["variablesReference"] = Raw(() => [..edges.Select(EdgeVariable)]),
        });
        if (Field(why, "stuck?") is BooleanValue { Value: true })
            parts.Add(Variable("why-stuck", why));
        return parts;
    }

    private JsonObject Plain(string name, SExprBase? value) =>
        new() { ["name"] = name, ["value"] = Word(value), ["variablesReference"] = 0 };

    // blocked-on-put · 2/2 workers · in 301 out 297
    private JsonObject NodeVariable(string id, SExprBase node)
    {
        var workers = Field(node, "workers") is VectorValue { Items.Length: 2 } w ? $"{w[0].ToSyntax()}/{w[1].ToSyntax()}" : "0/0";
        var text = $"{Word(Field(node, "state"))} · {workers} workers · in {Word(Field(node, "in"))} out {Word(Field(node, "out"))}";
        return new JsonObject
        {
            ["name"] = id, ["value"] = text, ["type"] = Word(Field(node, "kind")),
            ["variablesReference"] = Raw(() => Details(node)),
        };
    }

    // 50/50 ▲4 waiting: the depth over the capacity, and how many puts or takes are waiting.
    private JsonObject EdgeVariable(SExprBase edge)
    {
        var cap = Field(edge, "cap") is IntValue c ? c.Value.ToString(CultureInfo.InvariantCulture) : "unbounded";
        var text = $"{Word(Field(edge, "depth"))}/{cap}";
        if (Field(edge, "pending-puts") is IntValue { Value: > 0 } puts) text += $" ▲{puts.Value} waiting";
        if (Field(edge, "pending-takes") is IntValue { Value: > 0 } takes) text += $" ▼{takes.Value} waiting";
        if (Field(edge, "closed") is BooleanValue { Value: true }) text += " closed";
        return new JsonObject
        {
            ["name"] = $"{Word(Field(edge, "from"))} -> {Word(Field(edge, "to"))}", ["value"] = text, ["type"] = "edge",
            ["variablesReference"] = Raw(() => Details(edge)),
        };
    }

    // Each entry of a map of a snapshot, named without the colon, and opened where it is a map or a collection.
    private JsonArray Details(SExprBase map) =>
        [..((MapValue)map).Items.OrderBy(p => Word(p.Key), StringComparer.Ordinal).Select(p => p.Value is KeywordValue ? Plain(Word(p.Key), p.Value) : Variable(Word(p.Key), p.Value))];

    // ---- requests

    private JsonObject Flows()
    {
        var flows = new JsonArray();
        foreach (var flow in RegisteredFlows())
        {
            var snapshot = Snapshot(flow);
            flows.Add(new JsonObject
            {
                ["id"] = IdOf(flow), ["name"] = Word(Field(snapshot, "name")), ["status"] = Word(Field(snapshot, "status")),
                ["nodes"] = (Field(snapshot, "nodes") as MapValue)?.Count ?? 0,
                ["diagnosis"] = Json.Of(Field(snapshot, "diagnosis")),
            });
        }
        return new JsonObject { ["flows"] = flows };
    }

    private JsonObject FlowGraph(JsonObject a)
    {
        var flow = FlowById(a);
        var graph = (JsonObject)Json.Of(Debugger.Quietly(() => CallGlobal("flow/graph-info", flow)))!;
        graph["id"] = IdOf(flow);
        return graph;
    }

    private static readonly string[] ControlActions = ["pause", "resume", "drain", "stop"];

    private JsonObject FlowControl(JsonObject a)
    {
        var flow = FlowById(a);
        var action = a["action"]?.GetValue<string>();
        if (action is null || !ControlActions.Contains(action))
            throw new ArgumentException($"The action of lispish/flowControl is one of {string.Join(", ", ControlActions)}");
        // The task each gives is not waited for: a stopped program could not run it to its end, and the client has the
        // lispish/flowState event for how the flow goes on.
        Debugger.Quietly(() => CallGlobal($"flow/{action}", flow));
        var status = Debugger.Quietly(() => CallGlobal("flow/status", flow));
        return new JsonObject { ["id"] = IdOf(flow), ["status"] = Word(status), ["requested"] = action };
    }

    // ---- breakpoints on nodes

    // The lines of a file on which the clause of a node of a flow or pipeline form begins. A file that cannot be read or
    // parsed has none, and its lines stop as lines.
    private static HashSet<int> NodeLines(string source)
    {
        var lines = new HashSet<int>();
        try
        {
            if (!File.Exists(source)) return lines;
            foreach (var form in Parser.ParseAll(File.ReadAllText(source))) FindFlowForms(form, lines);
        }
        catch (Exception e) when (e is ParseException or IOException or UnauthorizedAccessException)
        {
            lines.Clear();
        }
        return lines;
    }

    private static readonly string[] NotNodes = ["defaults", "on-error"];

    private static void FindFlowForms(SExprBase form, HashSet<int> lines)
    {
        IEnumerable<SExprBase> items = form switch { List l => l, VectorValue v => v.Items, _ => [] };
        var list = items.ToList();
        if (form is List { Position.HasLocation: true } && list is [Symbol { Name: "flow" or "pipeline" }, ..])
            foreach (var child in list.Skip(1))
                if (child is List { Position.HasLocation: true } clause && !(clause.Take(1).FirstOrDefault() is Symbol head && NotNodes.Contains(head.Name)))
                    lines.Add(clause.Position.Line);
        foreach (var child in list) FindFlowForms(child, lines);
    }

    // ---- stepping items

    private static readonly string[] StepModes = ["node", "item"];

    private JsonObject FlowStep(JsonObject a)
    {
        var flow = FlowById(a);
        var mode = a["mode"]?.GetValue<string>();
        if (mode is null || !StepModes.Contains(mode))
            throw new ArgumentException($"The mode of lispish/flowStep is one of {string.Join(", ", StepModes)}");
        // The answer is to the request. Where the item is now is the lispish/flowStepped event, sent when the flow has
        // taken the step, which a stopped program cannot do until it goes on.
        Debugger.Quietly(() => CallGlobal("flow/%step!", flow, new KeywordValue(mode)));
        return new JsonObject { ["id"] = IdOf(flow), ["mode"] = mode };
    }

    private void OnFlowStepped(FlowStep step)
    {
        try
        {
            SendStepped(step);
        }
        catch (InvalidOperationException)
        {
            // the client has gone
        }
    }

    private void SendStepped(FlowStep step) =>
        Send("lispish/flowStepped", new JsonObject
        {
            ["id"] = step.Flow, ["from"] = step.From, ["node"] = step.Node, ["ended"] = step.Node is null,
            ["itemSummary"] = step.Item, ["path"] = new JsonArray([..step.Path.Select(n => (JsonNode)n)]),
        });

    // ---- the lispish/flowState event

    private void StartWatching(int intervalMs)
    {
        _watcher?.Dispose();
        _watcher = new FlowWatcher(Math.Max(intervalMs, 20), RegisteredFlows, Snapshot, (snapshot, final) =>
        {
            var body = (JsonObject)Json.Of(snapshot)!;
            body.Remove("graph");
            body["final"] = final;
            Send("lispish/flowState", body);
        });
    }

    /// <summary>
    /// Samples every registered flow (flow/registered: those running and the last that ended) on a timer, and sends a flow's
    /// state when it differs from the one last sent (not counting the time and the rates, which always do) and once more, as
    /// final, when it has ended. The timer is the throttle. It is not flow/subscribe, whose calls are made by a process of the
    /// program and so wait for the scheduler that a stopped program holds.
    /// </summary>
    private sealed class FlowWatcher : IDisposable
    {
        private static readonly string[] Ended = ["completed", "stopped", "failed"];
        private readonly Func<IReadOnlyList<SExprBase>> _flows;
        private readonly Func<SExprBase, SExprBase> _snapshot;
        private readonly Action<SExprBase, bool> _send;
        private readonly Dictionary<long, string> _sent = []; // the state last sent of a flow that is running
        private readonly HashSet<long> _told = []; // the flows whose end has been sent
        private readonly Timer _timer;
        private readonly object _ticking = new();
        private bool _disposed;

        public FlowWatcher(int intervalMs, Func<IReadOnlyList<SExprBase>> flows, Func<SExprBase, SExprBase> snapshot, Action<SExprBase, bool> send)
        {
            (_flows, _snapshot, _send) = (flows, snapshot, send);
            _timer = new Timer(_ => Tick(), null, intervalMs, intervalMs);
        }

        public void Tick()
        {
            lock (_ticking)
            {
                if (_disposed) return;
                // Tick runs on a timer's thread, where an exception ends the adapter. A flow that cannot be read or sent now
                // may be at the next sample.
                try
                {
                    var registered = _flows();
                    foreach (var flow in registered.Where(f => !_told.Contains(IdOf(f))))
                    {
                        try
                        {
                            Sample(flow);
                        }
                        catch (Exception)
                        {
                            // one that cannot be read does not keep the others from being told of
                        }
                    }
                    var ids = registered.Select(IdOf).ToHashSet();
                    _told.RemoveWhere(id => !ids.Contains(id)); // the registry has let it go
                    foreach (var id in _sent.Keys.Where(id => !ids.Contains(id)).ToList()) _sent.Remove(id);
                }
                catch (Exception)
                {
                    // see above
                }
            }
        }

        private void Sample(SExprBase flow)
        {
            var id = IdOf(flow);
            var snapshot = _snapshot(flow);
            var ended = Ended.Contains(Word(Field(snapshot, "status")));
            var key = Json.Of(snapshot) is JsonObject body ? Changing(body) : "";
            if (ended || !_sent.TryGetValue(id, out var before) || before != key) _send(snapshot, ended);
            if (ended)
            {
                _sent.Remove(id);
                _told.Add(id);
            }
            else _sent[id] = key;
        }

        // What makes a state worth sending: all of it but the time it was taken and the rates, which drift on their own.
        private static string Changing(JsonObject snapshot)
        {
            var copy = (JsonObject)snapshot.DeepClone();
            copy.Remove("at");
            copy.Remove("graph");
            if (copy["nodes"] is JsonObject nodes)
                foreach (var (_, node) in nodes) (node as JsonObject)?.Remove("rate");
            return copy.ToJsonString();
        }

        public void Dispose()
        {
            _timer.Dispose();
            if (Monitor.TryEnter(_ticking, 1000)) // a sample that is being taken is waited for, but not for long
            {
                _disposed = true;
                Monitor.Exit(_ticking);
            }
        }
    }
}

/// <summary>Lispish data as JSON: keywords, symbols and strings are strings, maps are objects, kebab-case keys are camelCase.</summary>
internal static class Json
{
    private const int MaxDepth = 8, MaxText = 300;

    // A map from ids, as the nodes of a snapshot are, keeps its keys as they are: they are data, and are what other fields name.
    private static readonly string[] KeyedById = ["nodes", "mermaidIds"];

    // ofProgram marks a value of the program's, which can be any size, so its strings are cut. The language's own strings,
    // such as a diagram, a label or an error message, are what the panel draws and shows, and are sent whole.
    public static JsonNode? Of(SExprBase? value, int depth = 0, bool dataKeys = false, bool ofProgram = false)
    {
        switch (value)
        {
            case null or NilValue: return null;
            case BooleanValue b: return b.Value;
            case IntValue i: return i.Value;
            case DoubleValue d when double.IsFinite(d.Value): return d.Value;
            case FloatValue f when float.IsFinite(f.Value): return f.Value;
            case KeywordValue k: return k.Name;
            case Symbol s: return s.Name;
            case StringValue s: return ofProgram ? Cut(s.Value) : s.Value;
            case MapValue m when depth < MaxDepth:
                var o = new JsonObject();
                foreach (var (key, v) in m.Items.OrderBy(p => Key(p.Key), StringComparer.Ordinal))
                {
                    var name = dataKeys ? Plain(key) : Key(key);
                    o[name] = Of(v, depth + 1, !dataKeys && KeyedById.Contains(name), ofProgram || name == "item");
                }
                return o;
            case VectorValue v when depth < MaxDepth: return new JsonArray([..v.Items.Select(x => Of(x, depth + 1, ofProgram: ofProgram))]);
            case List l when depth < MaxDepth: return new JsonArray([..l.Select(x => Of(x, depth + 1, ofProgram: ofProgram))]);
            default: return Cut(value.ToSyntax());
        }
    }

    private static string Cut(string text) => text.Length <= MaxText ? text : text[..MaxText] + "…";

    private static string Plain(SExprBase key) =>
        key switch { KeywordValue k => k.Name, Symbol s => s.Name, StringValue s => s.Value, _ => key.ToSyntax() };

    private static string Key(SExprBase key)
    {
        var name = Plain(key);
        if (!name.Contains('-')) return name;
        var parts = name.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return name;
        return parts[0] + string.Concat(parts.Skip(1).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
    }
}
