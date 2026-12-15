using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // The text of each open document, by its URI.
    private readonly Dictionary<string, string> _documents = [];

    private static JsonObject Capabilities() => new()
    {
        ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 1 }, // 1: the whole text each time
        ["documentFormattingProvider"] = true,
        ["documentRangeFormattingProvider"] = true,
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
        ["foldingRangeProvider"] = true,
        ["selectionRangeProvider"] = true,
        ["completionProvider"] = new JsonObject { ["triggerCharacters"] = new JsonArray("(", "/", ":"), ["resolveProvider"] = true }
    };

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
            // The whole text is sent each time, so the last change is the document.
            var changes = parameters!["contentChanges"]!.AsArray();
            if (changes.Count > 0)
                Update((string)parameters["textDocument"]!["uri"]!, (string)changes[^1]!["text"]!);
        };
        _notifications["textDocument/didClose"] = parameters =>
        {
            var uri = (string)parameters!["textDocument"]!["uri"]!;
            _documents.Remove(uri);
            _definedNames.Remove(uri);
            _workspace.Close(uri);
            _clientUris.Remove(Workspace.Canonical(uri));
            PublishDiagnostics(uri, new JsonArray());
        };
    }

    // The names a document defined when it last parsed, as text being typed often does not.
    private readonly Dictionary<string, string[]> _definedNames = [];

    private void Update(string uri, string text)
    {
        _documents[uri] = text;
        _workspace.SetOpen(uri, text);
        _clientUris[Workspace.Canonical(uri)] = uri;
        if (Definitions.TryFind(text) is { } found) _definedNames[uri] = [.. found.Select(d => d.Name).Distinct()];
        PublishDiagnostics(uri, Diagnostics.Of(text));
    }

    private void PublishDiagnostics(string uri, JsonArray diagnostics) => Notify("textDocument/publishDiagnostics",
        new JsonObject { ["uri"] = uri, ["diagnostics"] = diagnostics });
}
