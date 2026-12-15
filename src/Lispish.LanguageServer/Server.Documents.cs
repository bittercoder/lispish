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
        ["documentSymbolProvider"] = true,
        ["definitionProvider"] = true,
        ["hoverProvider"] = true,
        ["completionProvider"] = new JsonObject { ["triggerCharacters"] = new JsonArray("(", "/", ":") }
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
            PublishDiagnostics(uri, new JsonArray());
        };
    }

    // The names a document defined when it last parsed, as text being typed often does not.
    private readonly Dictionary<string, string[]> _definedNames = [];

    private void Update(string uri, string text)
    {
        _documents[uri] = text;
        if (Definitions.TryFind(text) is { } found) _definedNames[uri] = [.. found.Select(d => d.Name).Distinct()];
        PublishDiagnostics(uri, Diagnostics.Of(text));
    }

    private void PublishDiagnostics(string uri, JsonArray diagnostics) => Notify("textDocument/publishDiagnostics",
        new JsonObject { ["uri"] = uri, ["diagnostics"] = diagnostics });

    private void RegisterFeatures()
    {
        _requests["textDocument/documentSymbol"] = parameters => Definitions.Symbols(TextOf(parameters));
        _requests["textDocument/definition"] = Definition;
        _requests["textDocument/hover"] = Hover;
        _requests["textDocument/completion"] = Completion;
        _requests["textDocument/formatting"] = parameters => Formatting.Edits(TextOf(parameters));
    }

    private JsonNode? Definition(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var position = parameters!["position"]!;
        var offset = index.Offset((int)position["line"]!, (int)position["character"]!);
        if (index.TokenAt(offset) is not var (start, end)) return null;
        var name = text[start..end];
        if (Definitions.Find(text).FirstOrDefault(d => d.Name == name && d.SymbolKind != 6) is not { } definition)
            return null;
        return new JsonObject
        {
            ["uri"] = (string)parameters["textDocument"]!["uri"]!,
            ["range"] = index.Range(definition.NameStart, definition.NameEnd)
        };
    }

    // The language's own names are known to an evaluator, which is made when first needed as it takes a moment.
    private Evaluator? _evaluator;
    private Evaluator Evaluator => _evaluator ??= new Evaluator();

    private JsonNode? Hover(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        if (index.TokenAt(CursorOffset(index, parameters)) is not var (start, end)) return null;
        var name = text[start..end];

        string? markdown = null;
        if (Definitions.Find(text).FirstOrDefault(d => d.Name == name && d.SymbolKind != 6) is { } definition)
            markdown = $"```lispish\n{definition.Signature(text)}\n```\n{definition.Form}";
        else if (Evaluator.Describe(name) is var (kind, signature))
            markdown = $"```lispish\n{signature ?? name}\n```\n{kind}";
        if (markdown is null) return null;

        return new JsonObject
        {
            ["contents"] = new JsonObject { ["kind"] = "markdown", ["value"] = markdown },
            ["range"] = index.Range(start, end)
        };
    }

    private JsonNode? Completion(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var cursor = CursorOffset(index, parameters);
        var items = new JsonArray();
        var completions = new Completer(Evaluator).Complete(text, cursor);
        var start = completions.Items.Count > 0 ? completions.Start : index.NameStart(cursor);
        if (start is { } from && from < cursor)
        {
            var typed = text[from..cursor];
            var range = index.Range(from, cursor);
            var own = _definedNames.GetValueOrDefault((string)parameters!["textDocument"]!["uri"]!, [])
                .Where(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase) && n != typed);
            foreach (var name in completions.Items.Concat(own).Distinct())
                items.Add(new JsonObject
                {
                    ["label"] = name,
                    ["kind"] = 3, // function: the commonest thing to call
                    ["textEdit"] = new JsonObject { ["range"] = range.DeepClone(), ["newText"] = name }
                });
        }

        return new JsonObject { ["isIncomplete"] = false, ["items"] = items };
    }

    private static int CursorOffset(TextIndex index, JsonNode? parameters) =>
        index.Offset((int)parameters!["position"]!["line"]!, (int)parameters["position"]!["character"]!);
}
