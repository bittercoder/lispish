using System.Text;
using System.Text.RegularExpressions;

namespace Lispish.LanguageServer;

/// <summary>A reference to the output of a node, as written after :in: its id, the port it reads, and where it is written.</summary>
internal sealed record FlowRef(string From, string? Port, int? Buffer, string? Overflow, string? Into, int Start, int End);

/// <summary>A node of a flow form as it is written: where, and what it reads.</summary>
internal sealed record FlowNode(string Id, string Kind, string Op, string Label, string Detail, int Start, int End, int IdStart, int IdEnd,
    IReadOnlyList<FlowRef> In, IReadOnlyList<string>? Ports);

/// <summary>A problem a flow form has, which the graph's validation would report, with where to show it.</summary>
internal sealed record FlowProblem(string Code, string Message, int Start, int End, bool IsWarning)
{
    /// <summary>A word written in what is underlined, and the one that was probably meant.</summary>
    public (string Written, string Name)? Meant { get; init; }
}

/// <summary>A flow or pipeline form of a document: its nodes and what is wrong with it, found from the text alone.</summary>
internal sealed record FlowForm(string Name, bool IsPipeline, int Start, int End, int NameStart, int NameEnd,
    IReadOnlyList<FlowNode> Nodes, IReadOnlyList<FlowProblem> Problems);

/// <summary>
/// Reads the flow and pipeline forms of a document from their text, without running anything: a flow's descriptors hold
/// functions that must not be run to draw it, and a document being typed does not always evaluate. The ids a pipeline
/// makes up follow the flow-macros.lsp rules (the name of the function, or the stage, made unique with -2, -3), and the
/// drawing follows flow-render.lsp; tests compare both with the real macros and renderer.
/// </summary>
internal static class Flows
{
    // The stage table of flow.lsp: op, kind, number of positional arguments, and which is the function (-1 for none).
    // A test compares it with the table that the language itself holds.
    private sealed record Stage(string Kind, int Args, int FnArg, string Shape);

    private static readonly Dictionary<string, Stage> Stages = new()
    {
        ["source"] = new("source", 1, 0, "single"),
        ["map"] = new("stage", 1, 0, "single"),
        ["filter"] = new("stage", 1, 0, "single"),
        ["mapcat"] = new("stage", 1, 0, "single"),
        ["batch"] = new("stage", 1, -1, "single"),
        ["distinct"] = new("stage", 0, -1, "single"),
        ["each"] = new("stage", 1, 0, "none"),
        ["split"] = new("split", 1, 0, "ports"),
        ["merge"] = new("merge", 0, -1, "single"),
        ["mult"] = new("mult", 0, -1, "taps"),
        ["pub"] = new("pub", 1, 0, "topics"),
        ["sink"] = new("sink", 1, 0, "none"),
        ["subflow"] = new("subflow", 1, 0, "ports")
    };

    private static readonly string[] Reserved = ["defaults", "on-error", "flow", "pipeline"];

    /// <summary>The ops of the stage table, for a test to compare with the language's own.</summary>
    internal static IReadOnlyDictionary<string, (string Kind, int Args, int FnArg)> StageTable =>
        Stages.ToDictionary(p => p.Key, p => (p.Value.Kind, p.Value.Args, p.Value.FnArg));

    // A node of the syntax tree. A vector is [ ... ], or #( ... ), which the syntax reads as a # and a list.
    private readonly record struct Item(Node Node, int Start, int End, bool Vector);

    private static List<Item> Items(IReadOnlyList<Node> nodes)
    {
        var items = new List<Item>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node.Kind == NodeKind.Atom && node.End == node.Start + 1 && i + 1 < nodes.Count
                && nodes[i + 1] is { Kind: NodeKind.List } list && list.Start == node.End)
            {
                items.Add(new Item(list, node.Start, list.End, true));
                i++;
            }
            else
            {
                items.Add(new Item(node, node.Start, node.End, node.Kind == NodeKind.Vector));
            }
        }

        return items;
    }

    /// <summary>The flow and pipeline forms at the top level of a text, in order.</summary>
    public static IReadOnlyList<FlowForm> Find(string text)
    {
        var forms = new List<FlowForm>();
        // Most documents have none, and are asked about on every hover and completion.
        if (!text.Contains("flow", StringComparison.Ordinal) && !text.Contains("pipeline", StringComparison.Ordinal)) return forms;
        foreach (var top in Syntax.Of(text).Top)
        {
            if (top.Kind != NodeKind.List || top.Children is not [{ Kind: NodeKind.Atom } head, { Kind: NodeKind.Atom } name, ..]) continue;
            var headText = text[head.Start..head.End];
            if (headText is not ("flow" or "pipeline")) continue;
            forms.Add(new Reader(text).Form(top, headText == "pipeline", name));
        }

        return forms;
    }

    private sealed class Reader(string text)
    {
        private readonly List<FlowNode> _nodes = [];
        private readonly List<FlowProblem> _problems = [];
        private readonly HashSet<string> _taken = [.. Reserved];

        private static bool IsClause(Item item) => !item.Vector && item.Node.Kind == NodeKind.List;

        private string Text(Node n) => text[n.Start..n.End];

        public FlowForm Form(Node top, bool isPipeline, Node name)
        {
            var body = Items(top.Children.Skip(2).ToList());
            // The ids that the user wrote come first, so that made-up ids steer clear of them.
            var clauses = isPipeline ? [] : body.Where(IsClause).ToList();
            // A string before the clauses says what the flow is for.
            var documented = body is [{ Node.Kind: NodeKind.String } first, ..] && text[first.Start] == '"';
            foreach (var word in isPipeline ? [] : body.Skip(documented ? 1 : 0).Where(i => !IsClause(i)))
                _problems.Add(new FlowProblem("bad-clause", "a clause of a flow is a list, such as (id descriptor [:in ref...])",
                    word.Start, word.End, false));
            foreach (var clause in clauses)
                if (ClauseKind(clause.Node) == "node") _taken.Add(Text(clause.Node.Children[0]));
            foreach (var pipeline in isPipeline ? [new Item(top, top.Start, top.End, false)] : clauses.Where(c => ClauseKind(c.Node) == "pipeline"))
                foreach (var step in ReadPipeline(pipeline.Node, isPipeline, report: false).Steps)
                    if (step.Explicit is { } explicitId) _taken.Add(explicitId);

            if (isPipeline) Pipeline(top, isPipeline);
            else
                foreach (var clause in clauses)
                    switch (ClauseKind(clause.Node))
                    {
                        case "node": NodeClause(clause.Node); break;
                        case "pipeline": Pipeline(clause.Node, false); break;
                    }

            Check();
            return new FlowForm(Text(name), isPipeline, top.Start, top.End, name.Start, name.End, _nodes, _problems);
        }

        private string ClauseKind(Node clause)
        {
            if (clause.Children is not [{ Kind: NodeKind.Atom } head, ..]) return "other";
            var word = Text(head);
            if (word.StartsWith(':') || word is "defaults" or "on-error") return "other";
            return word == "pipeline" ? "pipeline" : "node";
        }

        // ---- nodes

        private void NodeClause(Node clause)
        {
            var idNode = clause.Children[0];
            if (clause.Children.Count < 2 || clause.Children[1].Kind != NodeKind.List)
            {
                _problems.Add(new FlowProblem("bad-clause", "a node is written (id descriptor [:in ref...])",
                    clause.Start, clause.End, false));
                return;
            }
            var items = Items(clause.Children.Skip(1).ToList());
            var descriptor = items[0];
            var refs = new List<FlowRef>();
            var at = items.FindIndex(1, i => i.Node.Kind == NodeKind.Atom && Text(i.Node) == ":in");
            if (at > 0)
                foreach (var item in items.Skip(at + 1)) refs.Add(Ref(item));
            var (kind, op, label, detail, ports) = Describe(descriptor.Node, null);
            _nodes.Add(new FlowNode(Text(idNode), kind, op, label ?? Text(idNode), detail, clause.Start, clause.End, idNode.Start, idNode.End, refs, ports));
        }

        private sealed record Step(Node Node, string Op, string? Explicit, string Base, bool Source, List<Item> Options, bool IsStage = true);

        private (FlowRef? Start, List<Step> Steps) ReadPipeline(Node clause, bool isForm, bool report = true)
        {
            var body = Items(clause.Children.Skip(isForm ? 2 : 1).ToList());
            var steps = new List<Step>();
            FlowRef? start = null;
            if (body.Count >= 2 && body[0].Node.Kind == NodeKind.Atom && Text(body[0].Node) == ":in")
            {
                start = Ref(body[1]);
                body = body.Skip(2).ToList();
            }
            else if (body.Count > 0)
            {
                var first = body[0];
                var op = first.Node.Kind == NodeKind.List && !first.Vector ? StepOp(first.Node) : null;
                if (op == "source" && ReadStep(first.Node) is { } source) steps.Add(source);
                else
                    steps.Add(new Step(first.Node, "source", null,
                        first.Node.Kind == NodeKind.Atom && !first.Vector ? SymbolId(Text(first.Node)) : "source", true, [], IsStage: false));
                body = body.Skip(1).ToList();
            }

            foreach (var item in body)
                if (item.Node.Kind == NodeKind.List && !item.Vector && ReadStep(item.Node) is { } step) steps.Add(step);
                else if (report) _problems.Add(new FlowProblem("bad-step", $"a pipeline step is a call of a ch/ or flow/ stage, such as (ch/map f)", item.Start, item.End, false));
            return (start, steps);
        }

        private string? StepOp(Node list)
        {
            if (list.Children is not [{ Kind: NodeKind.Atom } head, ..]) return null;
            var word = Text(head);
            return word.StartsWith("ch/") ? word[3..] : word.StartsWith("flow/") ? word[5..] : null;
        }

        private Step? ReadStep(Node list)
        {
            var op = StepOp(list);
            if (op is null || !Stages.TryGetValue(op, out var stage)) return null;
            var items = Items(list.Children.Skip(1).ToList());
            string? explicitId = null;
            var options = new List<Item>();
            for (var i = 0; i < items.Count; i++)
            {
                if (i >= stage.Args && items[i].Node.Kind == NodeKind.Atom && Text(items[i].Node) == ":id" && i + 1 < items.Count
                    && items[i + 1].Node.Kind == NodeKind.Atom)
                {
                    explicitId = Text(items[i + 1].Node);
                    i++;
                }
                else
                {
                    options.Add(items[i]);
                }
            }

            var fn = stage.FnArg >= 0 && stage.FnArg < options.Count ? options[stage.FnArg] : (Item?)null;
            var baseId = fn is { Node.Kind: NodeKind.Atom, Vector: false } f ? SymbolId(Text(f.Node)) : op;
            return new Step(list, op, explicitId, baseId, op == "source", options);
        }

        private void Pipeline(Node clause, bool isForm)
        {
            var (start, steps) = ReadPipeline(clause, isForm);
            string? previous = null;
            foreach (var step in steps)
            {
                var id = step.Explicit ?? Fresh(step.Base);
                _taken.Add(id);
                var refs = new List<FlowRef>();
                if (step.Source is false && previous is null && start is not null) refs.Add(start);
                else if (previous is not null) refs.Add(new FlowRef(previous, null, null, null, null, step.Node.Start, step.Node.Start)); // implied, so written nowhere
                var (kind, op, label, detail, ports) = step.IsStage
                    ? Describe(step.Node, step.Options)
                    : ("source", "source", null, "source", null);
                _nodes.Add(new FlowNode(id, kind, op, label ?? id, detail, step.Node.Start, step.Node.End, step.Node.Start, step.Node.End, refs, ports));
                previous = id;
            }
        }

        private string Fresh(string baseId)
        {
            if (!_taken.Contains(baseId)) return baseId;
            for (var n = 2; ; n++)
                if (!_taken.Contains($"{baseId}-{n}")) return $"{baseId}-{n}";
        }

        // ---- descriptors

        // (kind, op, label, detail, ports) of a descriptor form such as (flow/map f :parallel 4).
        private (string Kind, string Op, string? Label, string Detail, IReadOnlyList<string>? Ports) Describe(Node descriptor, List<Item>? given)
        {
            var op = StepOp(descriptor);
            if (op is null) return ("unknown", "", null, "unknown", null);
            if (!Stages.TryGetValue(op, out var stage))
            {
                _problems.Add(new FlowProblem("unknown-kind",
                    $"unknown stage {op}; the stages are {string.Join(" ", Stages.Keys.Order(StringComparer.Ordinal))}", descriptor.Start, descriptor.End, false)
                    { Meant = Suggest.Similar(op, Stages.Keys) is [var stageMeant] ? (op, stageMeant) : null });
                return ("unknown", op, null, "unknown", null);
            }

            var items = given ?? Items(descriptor.Children.Skip(1).ToList());
            string? label = null;
            int? parallel = null, size = null;
            List<string>? ports = null;
            for (var i = stage.Args; i + 1 < items.Count; i += 2)
            {
                if (items[i].Node.Kind != NodeKind.Atom) continue;
                var key = Text(items[i].Node);
                var value = items[i + 1];
                if (key == ":label" && value.Node.Kind == NodeKind.String) label = Unquote(Text(value.Node));
                else if (key == ":parallel" && int.TryParse(Text(value.Node), out var p)) parallel = p;
                else if (key == ":ports" && value.Vector) ports = [.. value.Node.Children.Where(c => c.Kind == NodeKind.Atom).Select(Text)];
            }

            if (op == "batch" && items.Count > 0 && int.TryParse(Text(items[0].Node), out var s)) size = s;
            var detail = stage.Kind switch
            {
                "stage" => op + (parallel > 1 ? $" x{parallel}" : "") + (op == "batch" && size is not null ? $" {size}" : ""),
                "split" when ports is not null => "split" + string.Concat(ports.Select(p => " " + p)),
                _ => stage.Kind
            };
            return (stage.Kind, op, label, detail, ports?.Select(p => p.TrimStart(':')).ToList());
        }

        private static string Unquote(string quoted) =>
            Regex.Replace(quoted[1..Math.Max(1, quoted.Length - 1)], @"\\(.)", m => m.Groups[1].Value == "n" ? "\n" : m.Groups[1].Value);

        // ---- references

        // An id, #(id :port), or either in a list with :buffer n and :slide, :drop or :block, and :into port.
        private FlowRef Ref(Item item)
        {
            var head = item;
            var rest = new List<Item>();
            if (!item.Vector && item.Node.Kind == NodeKind.List && item.Node.Children.Count > 0)
            {
                var inner = Items(item.Node.Children);
                head = inner[0];
                rest = inner.Skip(1).ToList();
            }

            var from = "";
            string? port = null;
            if (head.Vector)
            {
                var parts = head.Node.Children;
                if (parts.Count > 0) from = Text(parts[0]);
                if (parts.Count > 1) port = Text(parts[1]).TrimStart(':');
            }
            else if (head.Node.Kind == NodeKind.Atom)
            {
                from = Text(head.Node);
            }

            int? buffer = null;
            string? overflow = null, into = null;
            for (var i = 0; i < rest.Count; i++)
            {
                var word = Text(rest[i].Node);
                if (word == ":buffer" && i + 1 < rest.Count && int.TryParse(Text(rest[i + 1].Node), out var n))
                {
                    buffer = n;
                    i++;
                    if (i + 1 < rest.Count && Text(rest[i + 1].Node) is ":slide" or ":drop" or ":block")
                        overflow = Text(rest[++i].Node)[1..];
                }
                else if (word == ":into" && i + 1 < rest.Count)
                {
                    into = Text(rest[++i].Node).TrimStart(':');
                }
            }

            return new FlowRef(from, port, buffer, overflow, into, head.Start, head.End);
        }

        // ---- the checks of the graph's validation that need only the text

        private void Check()
        {
            var first = new Dictionary<string, FlowNode>();
            foreach (var node in _nodes)
                if (!first.TryAdd(node.Id, node))
                    _problems.Add(new FlowProblem("duplicate-id", $"node id \"{node.Id}\" is used by an earlier node too", node.IdStart, node.IdEnd, false));

            var readers = first.Keys.ToDictionary(id => id, _ => new List<FlowRef>());
            foreach (var node in _nodes)
                foreach (var r in node.In)
                    if (readers.TryGetValue(r.From, out var list)) list.Add(r);

            foreach (var node in _nodes)
            {
                var known = node.Kind != "unknown";
                foreach (var r in node.In)
                {
                    if (!first.TryGetValue(r.From, out var producer))
                    {
                        var near = first.Keys.Select(k => (k, d: Distance(r.From, k))).Where(p => p.d <= 2).OrderBy(p => p.d).Select(p => p.k).FirstOrDefault();
                        _problems.Add(new FlowProblem("unbound-input",
                            $"input \"{r.From}\" is not a node" + (near is null ? "" : $"; did you mean \"{near}\"?"), r.Start, r.End, false)
                            { Meant = near is null ? null : (r.From, near) });
                    }
                    else if (producer.Kind != "unknown")
                    {
                        PortProblem(producer, r);
                    }
                }

                if (!known) continue;
                Arity(node);
                if (first[node.Id] == node) Unread(node, readers[node.Id]);
            }

            Cycles(first);
        }

        private void PortProblem(FlowNode producer, FlowRef r)
        {
            var shape = Stages[producer.Op].Shape;
            var word = producer.Kind;
            string? detail = null;
            switch (shape)
            {
                case "none": detail = $"{word} {producer.Id} has no output to read"; break;
                case "single" or "taps" when r.Port is not null:
                    detail = $"port {r.Port} of {word} {producer.Id} is not offered: {word} {producer.Id} offers no ports"; break;
                case "topics" when r.Port is null:
                    detail = $"{word} {producer.Id} needs a topic: read it as #({producer.Id} :topic)"; break;
                case "ports" when producer.Ports is { } ports && (r.Port is null ? !(ports.Count == 1 && producer.Kind == "subflow") : !ports.Contains(r.Port)):
                    detail = $"{(r.Port is null ? "no port" : $"port {r.Port}")} of {word} {producer.Id} is read, but {word} {producer.Id} offers {string.Join(" ", ports.Select(p => ":" + p))}"; break;
            }

            if (detail is not null) _problems.Add(new FlowProblem("port-not-offered", detail, r.Start, r.End, false));
        }

        private void Arity(FlowNode node)
        {
            var got = node.In.Count;
            var (low, high) = node.Kind switch { "source" => (0, 0), "merge" => (1, int.MaxValue), "subflow" => (-1, -1), _ => (1, 1) };
            if (low < 0) return;
            string? message = null;
            if (low == high && got != low)
                message = $"a {node.Kind} takes {(low == 0 ? "no input" : $"exactly {low} input")}, got {got}";
            else if (high == int.MaxValue && got < low)
                message = $"a {node.Kind} takes {low} or more inputs, got {got}";
            if (message is not null) _problems.Add(new FlowProblem("input-arity", message, node.IdStart, node.IdEnd, false));
            else if (node.Kind == "merge" && got == 1)
                _problems.Add(new FlowProblem("merge-one-input", "a merge of one input is valid but pointless", node.IdStart, node.IdEnd, true));
        }

        private void Unread(FlowNode node, List<FlowRef> readers)
        {
            const string hint = "; connect it or end it with a sink";
            var shape = Stages[node.Op].Shape;
            switch (shape)
            {
                case "single" or "topics" when readers.Count == 0:
                    _problems.Add(new FlowProblem("unread-output", "output is not read" + hint, node.IdStart, node.IdEnd, false));
                    break;
                case "taps" when readers.Count == 0:
                    _problems.Add(new FlowProblem("mult-no-taps", "mult has no taps; its items would be lost", node.IdStart, node.IdEnd, false));
                    break;
                case "ports" when node.Ports is { } ports && node.Kind == "split":
                    foreach (var port in ports.Where(p => readers.All(r => r.Port != p)))
                        _problems.Add(new FlowProblem("unread-output", $"output :{port} is not read" + hint, node.IdStart, node.IdEnd, false));
                    break;
            }
        }

        private void Cycles(Dictionary<string, FlowNode> byId)
        {
            var colour = new Dictionary<string, int>();
            var order = _nodes.Select(n => n.Id).Distinct().ToList();
            var successors = order.ToDictionary(id => id,
                id => _nodes.Where(n => n.In.Any(r => r.From == id)).Select(n => n.Id).Distinct().ToList());
            var reported = new HashSet<string>();

            void Visit(string id, List<string> path)
            {
                colour[id] = 1;
                path.Add(id);
                foreach (var next in successors[id])
                {
                    if (colour.GetValueOrDefault(next) == 1)
                    {
                        var cycle = path.SkipWhile(p => p != next).ToList();
                        var start = cycle.OrderBy(order.IndexOf).First();
                        var at = cycle.IndexOf(start);
                        var rotated = cycle.Skip(at).Concat(cycle.Take(at)).ToList();
                        if (reported.Add(string.Join(">", rotated)))
                        {
                            var node = byId[start];
                            _problems.Add(new FlowProblem("cycle", $"cycle {string.Join(" -> ", rotated.Append(start))}; feedback loops are not allowed",
                                node.IdStart, node.IdEnd, false));
                        }
                    }
                    else if (!colour.ContainsKey(next))
                    {
                        Visit(next, path);
                    }
                }

                path.RemoveAt(path.Count - 1);
                colour[id] = 2;
            }

            foreach (var id in order)
                if (!colour.ContainsKey(id)) Visit(id, []);
        }

        private static int Distance(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (var i = 1; i <= a.Length; i++)
            {
                var diagonal = row[0];
                row[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var above = row[j];
                    row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diagonal = above;
                }
            }

            return row[b.Length];
        }
    }

    /// <summary>The id a name gives: the last part of a qualified name, without the dot of a method.</summary>
    private static string SymbolId(string name)
    {
        var slash = name.LastIndexOf('/');
        var tail = slash >= 0 && slash + 1 < name.Length ? name[(slash + 1)..] : name;
        return tail.Length > 1 && tail.StartsWith('.') ? tail[1..] : tail;
    }

    // ---- Mermaid

    /// <summary>The Mermaid id of each node id: n_ and the id with each character that is not an ASCII letter or digit replaced.</summary>
    public static IReadOnlyDictionary<string, string> MermaidIds(FlowForm form)
    {
        var ids = new Dictionary<string, string>();
        var used = new HashSet<string>();
        foreach (var node in form.Nodes)
        {
            if (ids.ContainsKey(node.Id)) continue;
            var text = Sanitise(node.Id);
            var candidate = text;
            for (var n = 2; used.Contains(candidate); n++) candidate = $"{text}_{n}";
            used.Add(candidate);
            ids[node.Id] = candidate;
        }

        return ids;
    }

    private static string Sanitise(string id)
    {
        var result = new StringBuilder("n_");
        foreach (var c in id)
            result.Append(c switch
            {
                (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') => c.ToString(),
                '?' => "_q",
                '!' => "_x",
                '*' => "_s",
                '>' => "_to",
                '<' => "_from",
                '/' => "__",
                _ => "_"
            });
        return result.ToString();
    }

    private static string Escape(string s) => s.Replace("#", "#35;").Replace("\"", "#quot;").Replace("<", "#lt;").Replace(">", "#gt;")
        .Replace("&", "#amp;").Replace("`", "#96;").Replace("|", "#124;").Replace("\r", "").Replace("\n", "<br/>");

    private static string Shape(string kind, string text) => kind switch
    {
        "source" => $"([\"{text}\"])",
        "split" or "pub" => $"{{\"{text}\"}}",
        "merge" => $"((\"{text}\"))",
        "mult" => $"{{{{\"{text}\"}}}}",
        "sink" => $"[[\"{text}\"]]",
        _ => $"[\"{text}\"]"
    };

    /// <summary>The words an edge is labelled with: its port, then its buffer. Null for neither.</summary>
    public static string? EdgeLabel(FlowRef r)
    {
        var parts = new List<string>();
        if (r.Port is not null) parts.Add(r.Port);
        if (r.Buffer is { } n) parts.Add(r.Overflow is { } o ? $"{o} {n}" : $"buf {n}");
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>The Mermaid flowchart of the form, as flow/->mermaid gives for its graph.</summary>
    public static string Mermaid(FlowForm form)
    {
        var ids = MermaidIds(form);
        var lines = new List<string> { "flowchart LR" };
        foreach (var node in form.Nodes)
            lines.Add($"  {ids[node.Id]}{Shape(node.Kind, "<b>" + Escape(node.Label) + "</b><br/><i>" + Escape(node.Detail) + "</i>")}");
        foreach (var node in form.Nodes)
            foreach (var r in node.In)
            {
                if (!ids.TryGetValue(r.From, out var from)) continue;
                var label = EdgeLabel(r);
                lines.Add(label is null
                    ? $"  {from} --> {ids[node.Id]}"
                    : $"  {from} -->|{(Regex.IsMatch(label, "^[A-Za-z0-9 ,/*_.-]+$") ? label : "\"" + Escape(label) + "\"")}| {ids[node.Id]}");
            }

        lines.AddRange(
        [
            "  classDef idle fill:#eee,stroke:#999,color:#333",
            "  classDef running fill:#cfe8ff,stroke:#2b7bd6,color:#123",
            "  classDef blocked fill:#ffe9b3,stroke:#d69a00,color:#432",
            "  classDef failed fill:#ffc9c9,stroke:#d62b2b,color:#400",
            "  classDef done fill:#d4f2d4,stroke:#2b9a2b,color:#042"
        ]);
        return string.Join("\n", lines);
    }
}
