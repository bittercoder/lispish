using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // The text of each open document, by its URI.
    private readonly Dictionary<string, string> _documents = [];

    private static JsonObject Capabilities() => new()
    {
        ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 1 }, // 1: the whole text each time
        ["documentFormattingProvider"] = true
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
            PublishDiagnostics(uri, new JsonArray());
        };
    }

    private void Update(string uri, string text)
    {
        _documents[uri] = text;
        PublishDiagnostics(uri, Diagnostics.Of(text));
    }

    private void PublishDiagnostics(string uri, JsonArray diagnostics) => Notify("textDocument/publishDiagnostics",
        new JsonObject { ["uri"] = uri, ["diagnostics"] = diagnostics });

    private void RegisterFeatures()
    {
        _requests["textDocument/formatting"] = parameters => Formatting.Edits(TextOf(parameters));
    }
}
