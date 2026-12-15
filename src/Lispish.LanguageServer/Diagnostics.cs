using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>Turns what the parser finds wrong with a document into LSP diagnostics.</summary>
internal static class Diagnostics
{
    private const int Error = 1;

    public static JsonArray Of(string text)
    {
        var result = new JsonArray();
        try
        {
            Parser.ParseAll(text);
        }
        catch (ParseException e)
        {
            e.Code = new SourceText(null, text);
            var diagnostic = e.Diagnostic;
            var label = diagnostic.Primary ?? new Label(new SourcePosition(e.Line, e.Column), e.Detail);
            var message = label.Text ?? e.Detail;
            if (diagnostic.Hint is { Length: > 0 } hint) message += "\n" + hint;
            result.Add(new JsonObject
            {
                ["range"] = Range(label.At, Math.Max(1, label.Length)),
                ["severity"] = Error,
                ["source"] = "lispish",
                ["message"] = message
            });
        }

        return result;
    }

    /// <summary>A range of characters on one line, from a 1-based position.</summary>
    public static JsonObject Range(SourcePosition at, int length) => new()
    {
        ["start"] = Position(at.Line - 1, at.Column - 1),
        ["end"] = Position(at.Line - 1, at.Column - 1 + length)
    };

    public static JsonObject Position(int line, int character) => new() { ["line"] = line, ["character"] = character };
}
