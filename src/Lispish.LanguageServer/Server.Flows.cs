using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>
/// What the editor knows of flow and pipeline forms without running them: their graph, problems, lenses, hover,
/// definitions of node ids, completion of ids after :in, and outline. See <see cref="Flows"/>.
/// </summary>
internal sealed partial class Server
{
    private const int ErrorSeverity = 1, WarningSeverity = 2;

    private void RegisterFlowHandlers() => _requests["lispish/flowGraph"] = FlowGraph;

    // ---- the graph of a form, for the client to draw

    // lispish/flowGraph { textDocument, position? | index? [, name?] } gives the graph of the form at the position, or the
    // form of that index among the document's flow forms (the first by default), or null when there is none. With a name
    // it is the form of that name nearest the index, which is how a panel keeps to its form as others are added above it.
    private JsonNode? FlowGraph(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var forms = Flows.Find(text);
        var wanted = (int?)parameters!["index"] ?? 0;
        var at = parameters["name"] is { } name
            ? Enumerable.Range(0, forms.Count).Where(i => forms[i].Name == (string)name!).OrderBy(i => Math.Abs(i - wanted)).DefaultIfEmpty(-1).First()
            : parameters["position"] is not null
                ? forms.ToList().FindIndex(f => f.Start <= CursorOffset(index, parameters) && CursorOffset(index, parameters) <= f.End)
                : wanted;
        return at >= 0 && at < forms.Count ? GraphJson(forms[at], at, index) : null;
    }

    private static JsonObject GraphJson(FlowForm form, int at, TextIndex index)
    {
        var nodes = new JsonArray();
        var edges = new JsonArray();
        foreach (var node in form.Nodes)
        {
            var references = new JsonArray();
            foreach (var r in node.In)
            {
                references.Add(r.From);
                edges.Add(new JsonObject
                {
                    ["from"] = r.From, ["to"] = node.Id, ["port"] = r.Port, ["into"] = r.Into, ["buffer"] = r.Buffer,
                    ["overflow"] = r.Overflow, ["label"] = Flows.EdgeLabel(r), ["range"] = index.Range(r.Start, r.End)
                });
            }

            nodes.Add(new JsonObject
            {
                ["id"] = node.Id, ["kind"] = node.Kind, ["op"] = node.Op, ["label"] = node.Label, ["detail"] = node.Detail,
                ["range"] = index.Range(node.Start, node.End), ["idRange"] = index.Range(node.IdStart, node.IdEnd), ["in"] = references
            });
        }

        var problems = new JsonArray();
        foreach (var p in form.Problems)
            problems.Add(new JsonObject
            {
                ["code"] = p.Code, ["message"] = p.Message, ["severity"] = p.IsWarning ? WarningSeverity : ErrorSeverity,
                ["range"] = index.Range(p.Start, p.End)
            });
        var mermaidIds = new JsonObject();
        foreach (var (id, mermaid) in Flows.MermaidIds(form)) mermaidIds[id] = mermaid;
        return new JsonObject
        {
            ["name"] = form.Name, ["kind"] = form.IsPipeline ? "pipeline" : "flow", ["index"] = at,
            ["range"] = index.Range(form.Start, form.End), ["nameRange"] = index.Range(form.NameStart, form.NameEnd),
            ["nodes"] = nodes, ["edges"] = edges, ["problems"] = problems, ["mermaid"] = Flows.Mermaid(form), ["mermaidIds"] = mermaidIds
        };
    }

    // ---- diagnostics

    private void AddFlowProblems(List<Finding> result, string text)
    {
        var index = new TextIndex(text);
        foreach (var form in Flows.Find(text))
            foreach (var p in form.Problems)
            {
                if (SeverityOf("flow", p.IsWarning ? WarningSeverity : ErrorSeverity) is not (> 0 and var severity)) continue;
                result.Add(new Finding(new JsonObject
                {
                    ["range"] = index.Range(p.Start, p.End), ["severity"] = severity, ["source"] = "lispish",
                    ["code"] = "flow-" + p.Code, ["message"] = $"flow {form.Name}: {p.Message}"
                }, p.Meant is var (written, meant) ? [.. Advice.Renames(written, [meant])(text, new TextRange(p.Start, p.End))] : []));
            }
    }

    // ---- code lenses

    // "Show graph" above each form, and "Watch live" too when the setting for it is on.
    private void AddFlowLenses(JsonArray lenses, string uri, string text, TextIndex index)
    {
        var forms = Flows.Find(text);
        for (var i = 0; i < forms.Count; i++)
        {
            var range = index.Range(forms[i].Start, forms[i].NameEnd);
            lenses.Add(Lens(range, "Show graph", "lispish.showFlowGraph", uri, i));
            if (_flowLive) lenses.Add(Lens(range, "Watch live", "lispish.watchFlow", uri, i));
        }
    }

    private static JsonObject Lens(JsonObject range, string title, string command, string uri, int form) => new()
    {
        ["range"] = range.DeepClone(),
        ["command"] = new JsonObject { ["title"] = title, ["command"] = command, ["arguments"] = new JsonArray(uri, form) }
    };

    // ---- node ids in the text

    // The node of a form whose id is written at the offset, as the head of its clause or as an input reference.
    private static (FlowForm Form, FlowNode Node)? NodeIdAt(string text, int offset)
    {
        foreach (var form in Flows.Find(text).Where(f => f.Start <= offset && offset <= f.End))
        {
            foreach (var node in form.Nodes.Where(n => n.IdEnd - n.IdStart < n.End - n.Start && n.IdStart <= offset && offset <= n.IdEnd))
                return (form, node);
            foreach (var r in form.Nodes.SelectMany(n => n.In).Where(r => r.End > r.Start && r.Start <= offset && offset <= r.End))
                if (form.Nodes.FirstOrDefault(n => n.Id == r.From) is { } target) return (form, target);
        }

        return null;
    }

    private static FlowNode? FlowDefinition(string text, int offset) => NodeIdAt(text, offset) is var (_, node) ? node : null;

    private static JsonNode? FlowHover(string text, TextIndex index, int offset)
    {
        if (NodeIdAt(text, offset) is not var (form, node)) return null;
        string List(IEnumerable<string> ids) => ids.Any() ? string.Join(", ", ids.Select(i => $"`{i}`")) : "none";
        var inputs = node.In.Select(r => r.Port is null ? r.From : $"{r.From}.{r.Port}");
        var consumers = form.Nodes.Where(n => n.In.Any(r => r.From == node.Id)).Select(n => n.Id);
        var what = node.Kind == "stage" ? $"{node.Op} stage" : node.Kind;
        var markdown = $"**{node.Id}** ({what}) in flow `{form.Name}`\n\ninputs: {List(inputs)}\n\nconsumers: {List(consumers)}";
        return new JsonObject
        {
            ["contents"] = new JsonObject { ["kind"] = "markdown", ["value"] = markdown },
            ["range"] = index.Range(node.IdStart, node.IdEnd)
        };
    }

    // ---- completion of ids after :in

    private static void AddFlowCompletions(JsonArray items, string text, TextIndex index, int cursor)
    {
        var forms = Flows.Find(text);
        if (forms.Count == 0) return;
        foreach (var top in Syntax.Of(text).Top.Where(n => n.Kind == NodeKind.List && n.Start < cursor && cursor <= n.End && n.Children.Count > 0
                     && text[n.Children[0].Start..n.Children[0].End] is "flow" or "pipeline"))
        {
            // The clause that holds the cursor, or the form itself for a pipeline form, after an :in.
            var clause = top.Children.Skip(1).FirstOrDefault(c => c.Kind == NodeKind.List && c.Start < cursor && cursor <= c.End) ?? top;
            if (!clause.Children.Any(c => c.Kind == NodeKind.Atom && text[c.Start..c.End] == ":in" && c.End <= cursor)) continue;
            var from = index.NameStart(cursor) ?? cursor;
            var range = index.Range(from, cursor);
            var typed = text[from..cursor];
            if (forms.FirstOrDefault(f => f.Start == top.Start) is not { } form) return;
            var order = 0;
            foreach (var node in form.Nodes.Where(n => !(n.Start < cursor && cursor <= n.End) && n.Id.StartsWith(typed, StringComparison.OrdinalIgnoreCase)))
                items.Insert(order, new JsonObject
                {
                    ["label"] = node.Id, ["kind"] = 6, ["detail"] = node.Detail, ["sortText"] = $"!{order++:D4}",
                    ["textEdit"] = new JsonObject { ["range"] = range.DeepClone(), ["newText"] = node.Id }
                });
            return;
        }
    }

    // ---- outline

    private static JsonArray WithFlowSymbols(string text)
    {
        var symbols = Definitions.Symbols(text);
        var index = new TextIndex(text);
        foreach (var form in Flows.Find(text))
        {
            var children = new JsonArray();
            foreach (var node in form.Nodes)
                children.Add(new JsonObject
                {
                    ["name"] = node.Id, ["detail"] = node.Detail, ["kind"] = 19, // object
                    ["range"] = index.Range(node.Start, node.End), ["selectionRange"] = index.Range(node.IdStart, node.IdEnd)
                });
            symbols.Add(new JsonObject
            {
                ["name"] = form.Name, ["detail"] = form.IsPipeline ? "pipeline" : "flow", ["kind"] = 13,
                ["range"] = index.Range(form.Start, form.End), ["selectionRange"] = index.Range(form.NameStart, form.NameEnd),
                ["children"] = children
            });
        }

        return symbols;
    }
}
