using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // The text of each open document, by its URI.
    private readonly Dictionary<string, string> _documents = [];

    private static JsonObject Capabilities() => new()
    {
        ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 2 }, // 2: incremental
        ["workspace"] = new JsonObject
        {
            ["workspaceFolders"] = new JsonObject { ["supported"] = true, ["changeNotifications"] = true }
        },
        ["documentFormattingProvider"] = true,
        ["documentRangeFormattingProvider"] = true,
        ["documentOnTypeFormattingProvider"] = new JsonObject { ["firstTriggerCharacter"] = "\n", ["moreTriggerCharacter"] = new JsonArray([.. BracketPairs.Closers.Select(c => (JsonNode)c.ToString())]) },
        ["codeActionProvider"] = new JsonObject { ["codeActionKinds"] = new JsonArray("quickfix", "refactor.rewrite") },
        ["semanticTokensProvider"] = SemanticTokensCapability(),
        ["documentSymbolProvider"] = true,
        ["definitionProvider"] = true,
        ["typeDefinitionProvider"] = true,
        ["referencesProvider"] = true,
        ["documentHighlightProvider"] = true,
        ["renameProvider"] = new JsonObject { ["prepareProvider"] = true },
        ["hoverProvider"] = true,
        ["workspaceSymbolProvider"] = true,
        ["signatureHelpProvider"] = new JsonObject { ["triggerCharacters"] = new JsonArray(" ", "(") },
        ["inlayHintProvider"] = true,
        ["codeLensProvider"] = new JsonObject { ["resolveProvider"] = true },
        ["callHierarchyProvider"] = true,
        ["foldingRangeProvider"] = true,
        ["selectionRangeProvider"] = true,
        ["completionProvider"] = new JsonObject { ["triggerCharacters"] = new JsonArray("(", "/", ":", " "), ["resolveProvider"] = true }
    };

    // The document that a request is about.
    private static string UriOf([System.Diagnostics.CodeAnalysis.NotNull] JsonNode? parameters) => (string)parameters!["textDocument"]!["uri"]!;

    // The text of the document that a request is about.
    private string TextOf(JsonNode? parameters) =>
        parameters?["textDocument"]?["uri"] is { } uri && _documents.TryGetValue((string)uri!, out var text)
            ? text
            : throw new RpcException(RpcException.InvalidParams, "The document is not open");

    private void RegisterDocumentHandlers()
    {
        _notifications["textDocument/didOpen"] = parameters =>
        {
            var document = parameters!["textDocument"]!;
            Update((string)document["uri"]!, (string)document["text"]!);
        };
        _notifications["textDocument/didChange"] = parameters =>
        {
            var uri = UriOf(parameters);
            if (!_documents.TryGetValue(uri, out var text)) return;
            var changes = parameters["contentChanges"]!.AsArray();
            if (changes.Count == 0) return;
            // Each change is made to the text that the one before it left.
            foreach (var change in changes) text = ApplyChange(text, change!);
            Update(uri, text);
        };
        _notifications["textDocument/didClose"] = parameters =>
        {
            var uri = UriOf(parameters);
            _documents.Remove(uri);
            _stale.Remove(uri);
            _definedNames.Remove(uri);
            _dependencyShape.Remove(uri);
            _loadedBy.Remove(uri);
            _sharedWrites.Remove(uri);
            _workspace.Close(uri);
            _clientUris.Remove(Workspace.Canonical(uri));
            PublishDiagnostics(uri, new JsonArray());
            RepublishDependents(uri);
            RepublishSharers();
        };
    }

    // The names that each document defines.
    private readonly Dictionary<string, string[]> _definedNames = [];

    // What importers depend on in each document, as of when they were last told.
    private readonly Dictionary<string, string> _dependencyShape = [];

    // The open files that each document loaded, as of then, so that one it no longer loads is told too.
    private readonly Dictionary<string, string[]> _loadedBy = [];

    private static string ApplyChange(string text, JsonNode change)
    {
        var replacement = (string)change["text"]!;
        if (change["range"] is not { } range) return replacement; // no range: the whole text
        // Characters are UTF-16 code units, which is what a .NET string is made of.
        var index = new TextIndex(text);
        var start = index.Offset((int)range["start"]!["line"]!, (int)range["start"]!["character"]!);
        var end = index.Offset((int)range["end"]!["line"]!, (int)range["end"]!["character"]!);
        if (end < start) (start, end) = (end, start);
        return string.Concat(text.AsSpan(0, start), replacement, text.AsSpan(end));
    }

    private void Update(string uri, string text)
    {
        _documents[uri] = text;
        _workspace.SetOpen(uri, text);
        _clientUris[Workspace.Canonical(uri)] = uri;
        _definedNames[uri] = [.. Definitions.Find(text, FormsFor(uri)).Select(d => d.Name).Distinct()];
        Stale(uri);
        RepublishDependents(uri);
        RepublishSharers();
    }

    // The documents whose diagnostics are out of date, those that have waited longest first.
    private readonly List<string> _stale = [];

    private void Stale(string uri)
    {
        _findings.Remove(uri);
        _worked.Remove(uri);
        if (!_stale.Contains(uri)) _stale.Add(uri);
    }

    // One document at a time, so that what has arrived meanwhile is answered between them.
    private void PublishStale()
    {
        var uri = _stale[0];
        _stale.RemoveAt(0);
        BeginMessage();
        try
        {
            PublishDiagnostics(uri, Json(uri, _documents[uri], FindingsOf(uri, _documents[uri])));
        }
        catch (Exception e)
        {
            Log($"diagnostics of {uri} failed: {e}");
        }
    }

    // What an open file exports may have changed, and with it the diagnostics of the open files that import or are loaded by it.
    private void RepublishDependents(string uri)
    {
        if (_workspace.Find(uri) is not { } file) return;
        // Importers only depend on what the file exports and on how each definition is declared, not on its body.
        var seen = string.Join('\n', [file.ModuleName ?? "", .. file.Exports.Order(),
            .. file.Requires.Select(r => $"{r.Target}|{r.Alias}|{r.IsLoad}|{string.Join(',', r.Refer.Select(x => x.Local))}"), .. file.Definitions.Select(d => $"{d.Name}|{d.Form}|{DeclaredAs(file.Text, d)}")]);
        if (_dependencyShape.TryGetValue(uri, out var before) && before == seen) return;
        _dependencyShape[uri] = seen;
        foreach (var dependent in _workspace.Importers(file).Select(i => i.File).Where(f => f.IsOpen).DistinctBy(f => f.Uri))
            if (DisplayUri(dependent.Uri) is var shown && _documents.ContainsKey(shown))
                Stale(shown);
        // What a file loads has its global names.
        var loaded = file.ModuleName is null
            ? Reached(file, Loaded).Where(f => f.IsOpen).Select(f => DisplayUri(f.Uri)).ToArray()
            : [];
        foreach (var shown in loaded.Union(_loadedBy.GetValueOrDefault(uri) ?? []))
            if (_documents.ContainsKey(shown))
                Stale(shown);
        _loadedBy[uri] = loaded;
    }

    // For each open file that has atoms or agents of its own, which of them the files loaded with it name, as of when it
    // was last told.
    private readonly Dictionary<string, string> _sharedWrites = [];

    // The names written in each text that was asked about, which most changes leave as they were.
    private readonly ConditionalWeakTable<string, HashSet<string>> _written = [];

    // A file with no module is not judged to know what an atom holds where a file loaded with it names the atom.
    private void RepublishSharers()
    {
        foreach (var uri in _documents.Keys)
        {
            if (_workspace.Find(uri) is not { ModuleName: null } file) continue;
            var cells = file.Definitions.Where(d => DefinitionHeads.IsDefine(d.Form) && HoldsCell(file.Text, d)).ToList();
            if (cells.Count == 0) continue;
            var others = LoadedWith(file).Select(other => _written.GetValue(other.Text, Atoms)).ToList();
            var named = string.Join('\n', cells.Select(d => d.Name)
                .Where(name => others.Any(written => written.Contains(name))).Order(StringComparer.Ordinal));
            var told = _sharedWrites.TryGetValue(uri, out var before);
            _sharedWrites[uri] = named;
            if (told && before != named) Stale(uri);
        }
    }

    private static bool HoldsCell(string text, Definition d)
    {
        var written = text.AsSpan(d.Start, d.End - d.Start);
        return written.Contains("(atom", StringComparison.Ordinal) || written.Contains("(agent", StringComparison.Ordinal);
    }

    private static HashSet<string> Atoms(string text)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<Node>(Syntax.Of(text).Top);
        while (pending.TryPop(out var node))
            if (node.Kind == NodeKind.Atom) found.Add(text[node.Start..node.End]);
            else
                foreach (var child in node.Children)
                    pending.Push(child);
        return found;
    }

    // The other files that this one may run with: those that load it, and all that those and it load.
    private IEnumerable<FileInfo> LoadedWith(FileInfo file) =>
        Reached(file, next => Loaded(next).Concat(Loaders(next)));

    private IEnumerable<FileInfo> Loaded(FileInfo file) =>
        file.Requires.Where(r => r.IsLoad).Select(r => _workspace.Resolve(file, r)).OfType<FileInfo>();

    // What a module loads is in its own scope, which a file that loads the module does not share.
    private IEnumerable<FileInfo> Loaders(FileInfo file) => file.ModuleName is null ? _workspace.Loaders(file) : [];

    // The files that a file shares its globals with because they load it, directly or through others.
    private IEnumerable<FileInfo> SharingLoaders(FileInfo file) =>
        file.ModuleName is null ? Reached(file, Loaders).Where(f => f.ModuleName is null) : [];

    // What a name is in a file that loads this one, where this one and what it requires have nothing of it.
    private Origin? OriginInLoader(FileInfo file, IReadOnlyList<FileInfo> loaders, string name) =>
        !file.Named(name).Any()
            ? loaders.Select(loader => _crossFile.OriginOf(loader, name)).OfType<Origin>()
                .Where(o => o.File != file).Distinct().Take(2).ToList() is [var only] ? only : null
            : null;

    // The other files that are reached from a file, directly or through others.
    private static IEnumerable<FileInfo> Reached(FileInfo file, Func<FileInfo, IEnumerable<FileInfo>> next)
    {
        var found = new Dictionary<string, FileInfo>(StringComparer.Ordinal) { [file.Uri] = file };
        var pending = new Queue<FileInfo>([file]);
        while (pending.TryDequeue(out var from))
            foreach (var other in next(from))
                if (found.TryAdd(other.Uri, other)) pending.Enqueue(other);

        found.Remove(file.Uri);
        return found.Values;
    }

    // How a definition is declared: its head, such as the name and parameters. A macro is its whole text, as its body is what callers see.
    private static string DeclaredAs(string text, Definition d)
    {
        var written = text[d.Start..d.End];
        if (d.Form.Contains("macro") || d.Head == "deftype") return written;
        var form = Syntax.OfPiece(written).Top.FirstOrDefault();
        if (form is not { Children.Count: > 1 }) return d.Signature(text);
        return TextDefinition.Of(written, form) is { } found
            ? $"{found.Name.TextIn(written)} {found.Parameters.TextIn(written)}"
            : form.Children[1].TextIn(written);
    }

    private void PublishDiagnostics(string uri, JsonArray diagnostics) => Notify("textDocument/publishDiagnostics",
        new JsonObject { ["uri"] = uri, ["diagnostics"] = diagnostics });
}
