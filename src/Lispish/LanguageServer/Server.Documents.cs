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
            _definedNames.Remove(uri);
            _dependencyShape.Remove(uri);
            _workspace.Close(uri);
            _clientUris.Remove(Workspace.Canonical(uri));
            PublishDiagnostics(uri, new JsonArray());
            RepublishDependents(uri);
        };
    }

    // The names a document defined when it last parsed, as text being typed often does not.
    private readonly Dictionary<string, string[]> _definedNames = [];

    // What importers depend on in each document, as of when they were last told.
    private readonly Dictionary<string, string> _dependencyShape = [];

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
        if (Definitions.TryFind(text, FormsFor(uri)) is { } found) _definedNames[uri] = [.. found.Select(d => d.Name).Distinct()];
        PublishDiagnostics(uri, Diagnose(uri, text));
        RepublishDependents(uri);
    }

    // What an open file exports may have changed, and with it the diagnostics of the open files that import it.
    private void RepublishDependents(string uri)
    {
        if (_workspace.Find(uri) is not { } file) return;
        // Importers only depend on what the file exports and on how each definition is declared, not on its body.
        var seen = string.Join('\n', [file.ModuleName ?? "", .. file.Exports.Order(), .. file.Definitions.Select(d => $"{d.Name}|{d.Form}|{DeclaredAs(file.Text, d)}")]);
        if (_dependencyShape.TryGetValue(uri, out var before) && before == seen) return;
        _dependencyShape[uri] = seen;
        foreach (var dependent in _workspace.Importers(file).Select(i => i.File).Where(f => f.IsOpen).DistinctBy(f => f.Uri))
            if (DisplayUri(dependent.Uri) is var shown && _documents.TryGetValue(shown, out var text))
                PublishDiagnostics(shown, Diagnose(shown, text));
    }

    // How a definition is declared: its head, such as the name and parameters. A macro is its whole text, as its body is what callers see.
    private static string DeclaredAs(string text, Definition d)
    {
        var written = text[d.Start..d.End];
        if (d.Form.Contains("macro")) return written;
        var form = Syntax.Of(written).Top.FirstOrDefault();
        if (form is not { Children.Count: > 1 }) return d.Signature(text);
        string Part(Node node) => written[node.Start..node.End];
        return TextDefinition.Of(written, form) is { } found
            ? $"{Part(found.Name)} {Part(found.Parameters)}"
            : Part(form.Children[1]);
    }

    private void PublishDiagnostics(string uri, JsonArray diagnostics) => Notify("textDocument/publishDiagnostics",
        new JsonObject { ["uri"] = uri, ["diagnostics"] = diagnostics });
}
