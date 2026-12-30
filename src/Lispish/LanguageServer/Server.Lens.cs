using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>Code lenses with reference counts, and the call hierarchy, over the workspace.</summary>
internal sealed partial class Server
{
    private void RegisterLensHandlers()
    {
        _requests["textDocument/codeLens"] = CodeLenses;
        _requests["codeLens/resolve"] = ResolveCodeLens;
        _requests["textDocument/prepareCallHierarchy"] = PrepareCallHierarchy;
        _requests["callHierarchy/incomingCalls"] = IncomingCalls;
        _requests["callHierarchy/outgoingCalls"] = OutgoingCalls;
    }

    // A lens for each top-level definition, left for the client to ask to have counted as it comes into view.
    private JsonNode? CodeLenses(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var uri = UriOf(parameters);
        var index = new TextIndex(text);
        var result = new JsonArray();
        // References cannot be counted in a file that does not parse.
        var counted = HalfWritten.Of(text).Broken.Count == 0 ? Definitions.Find(text, FormsFor(uri)) : [];
        foreach (var d in counted.Where(d => d.SymbolKind != 6))
            result.Add(new JsonObject
            {
                ["range"] = index.Range(d.NameStart, d.NameEnd),
                ["data"] = new JsonObject { ["uri"] = uri, ["name"] = d.Name }
            });
        AddFlowLenses(result, uri, text, index);
        return result;
    }

    private JsonNode? ResolveCodeLens(JsonNode? lens)
    {
        var resolved = lens!.DeepClone();
        if (lens["data"]?["uri"] is not { } uri || lens["data"]!["name"] is not { } name
            || _workspace.Find((string)uri!) is not { } file)
            return resolved;
        var sites = _crossFile.Sites(new Origin(file, (string)name!));
        var references = Usages(sites);
        var locations = new JsonArray();
        foreach (var site in references)
            locations.Add(new JsonObject
            {
                ["uri"] = DisplayUri(site.File.Uri),
                ["range"] = new TextIndex(site.File.Text).Range(site.Range.Start, site.Range.End)
            });
        resolved["command"] = new JsonObject
        {
            ["title"] = references.Count == 1 ? "1 reference" : $"{references.Count} references",
            ["command"] = "lispish.showReferences",
            ["arguments"] = new JsonArray((string)uri!, lens["range"]!["start"]!.DeepClone(), locations)
        };
        return resolved;
    }

    // The sites that use a name: not its definition, nor its mention in a module's export list or a require.
    private static List<Site> Usages(IEnumerable<Site> sites)
    {
        var headers = new Dictionary<string, List<TextRange>>();
        bool InHeader(Site site)
        {
            if (!headers.TryGetValue(site.File.Uri, out var ranges))
            {
                var text = site.File.Text;
                headers[site.File.Uri] = ranges =
                [
                    .. Syntax.Of(text).Top.Where(n => n.Kind == NodeKind.List && n.Children is [{ Kind: NodeKind.Atom } head, ..]
                            && text[head.Start..head.End] is "module" or "require")
                        .Select(n => new TextRange(n.Start, n.End))
                ];
            }

            return ranges.Any(r => r.Start <= site.Range.Start && site.Range.End <= r.End);
        }

        // The name that a defmethod is written with is not a use of the generic function.
        bool IsMethodName(Site site) => site.File.Definitions.Any(d => d.SymbolKind == 6 && d.NameStart == site.Range.Start);

        return [.. sites.Where(s => !s.IsDeclaration && !InHeader(s) && !IsMethodName(s))];
    }

    // ---- call hierarchy

    private JsonObject CallItem(FileInfo file, Definition d)
    {
        var index = new TextIndex(file.Text);
        var uri = DisplayUri(file.Uri);
        return new JsonObject
        {
            ["name"] = d.Name,
            ["kind"] = d.SymbolKind,
            ["uri"] = uri,
            ["range"] = index.Range(d.Start, d.End),
            ["selectionRange"] = index.Range(d.NameStart, d.NameEnd),
            ["data"] = new JsonObject { ["uri"] = uri, ["name"] = d.Name, ["start"] = d.Start }
        };
    }

    // What a call can name: a function or macro, or a record's constructor.
    private static Definition? FunctionNamed(FileInfo file, string name) =>
        file.Definitions.FirstOrDefault(d => d.Name == name && d.SymbolKind is 12 or 23);

    private JsonNode? PrepareCallHierarchy(JsonNode? parameters)
    {
        var uri = UriOf(parameters);
        var text = TextOf(parameters);
        if (_workspace.Find(uri) is not { } file
            || ResolverOf(UriOf(parameters), text)?.Resolve(CursorOffset(new TextIndex(text), parameters)) is not { IsLocal: false } resolution
            || _crossFile.OriginOf(file, resolution.Name) is not { File.IsBuiltIn: false } origin
            || FunctionNamed(origin.File, origin.Name) is not { } definition)
            return null;
        return new JsonArray(CallItem(origin.File, definition));
    }

    private (FileInfo File, Definition Definition)? ItemTarget(JsonNode? parameters) =>
        parameters?["item"]?["data"] is { } data && _workspace.Find((string)data["uri"]!) is { } file
            && file.Definitions.FirstOrDefault(d => d.Name == (string)data["name"]! && d.Start == (int?)data["start"])
                is { } definition
            ? (file, definition)
            : null;

    private JsonNode? IncomingCalls(JsonNode? parameters)
    {
        var result = new JsonArray();
        if (ItemTarget(parameters) is not var (file, definition)) return result;
        var callers = new List<(FileInfo File, Definition Caller, JsonArray Ranges)>();
        foreach (var site in Usages(_crossFile.Sites(new Origin(file, definition.Name))))
        {
            var caller = site.File.Definitions.FirstOrDefault(d => d.Start <= site.Range.Start && site.Range.End <= d.End);
            if (caller is null) continue;
            var entry = callers.FirstOrDefault(c => c.File.Uri == site.File.Uri && c.Caller.Start == caller.Start);
            if (entry.Ranges is null) callers.Add(entry = (site.File, caller, []));
            entry.Ranges.Add(new TextIndex(site.File.Text).Range(site.Range.Start, site.Range.End));
        }

        foreach (var (callerFile, caller, ranges) in callers)
            result.Add(new JsonObject { ["from"] = CallItem(callerFile, caller), ["fromRanges"] = ranges });
        return result;
    }

    private JsonNode? OutgoingCalls(JsonNode? parameters)
    {
        var result = new JsonArray();
        if (ItemTarget(parameters) is not var (file, definition) || ResolverOf(file.Uri, file.Text) is not { } resolver) return result;
        var index = new TextIndex(file.Text);
        var callees = new List<(FileInfo File, Definition Callee, JsonArray Ranges)>();
        foreach (var use in resolver.Uses.Where(u => !u.IsLocal && !u.IsDeclaration && definition.Start <= u.Range.Start && u.Range.End <= definition.End
                && !(definition.SymbolKind == 6 && u.Range.Start == definition.NameStart)))
        {
            if (_crossFile.OriginOf(file, use.Name) is not { File.IsBuiltIn: false } origin || FunctionNamed(origin.File, origin.Name) is not { } callee) continue;
            var entry = callees.FirstOrDefault(c => c.File.Uri == origin.File.Uri && c.Callee.Start == callee.Start);
            if (entry.Ranges is null) callees.Add(entry = (origin.File, callee, []));
            entry.Ranges.Add(index.Range(use.Range.Start, use.Range.End));
        }

        foreach (var (calleeFile, callee, ranges) in callees)
            result.Add(new JsonObject { ["to"] = CallItem(calleeFile, callee), ["fromRanges"] = ranges });
        return result;
    }
}
