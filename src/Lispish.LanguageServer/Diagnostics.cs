using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>A way to put right what a diagnostic reports, as changes between offsets of the document.</summary>
internal sealed record DocumentFix(string Title, Confidence Confidence, IReadOnlyList<(int Start, int End, string Text)> Edits);

/// <summary>A diagnostic as it is published, with the fixes that are offered for it.</summary>
internal sealed record Finding(JsonObject Diagnostic, IReadOnlyList<DocumentFix> Fixes);

/// <summary>Turns what the parser finds wrong with a document, and what a runtime diagnostic says, into LSP diagnostics.</summary>
internal static class Diagnostics
{
    private const int Error = 1;

    public static List<Finding> Of(string uri, string text)
    {
        var result = new List<Finding>();
        try
        {
            Parser.ParseAll(text);
        }
        catch (ParseException e)
        {
            e.Code = new SourceText(null, text);
            var at = new SourcePosition(e.Line, e.Column);
            result.Add(From(uri, text, e.Diagnostic, at, e.Detail, Error, null));
        }

        return result;
    }

    /// <summary>
    /// A diagnostic made of a runtime one, whose places are in this text. The label is what is shown where the editor
    /// underlines, so the hint follows it, and other places are related information.
    /// </summary>
    public static Finding From(string uri, string text, Diagnostic diagnostic, SourcePosition at, string detail,
        int severity, string? code)
    {
        var index = new TextIndex(text);
        var label = diagnostic.Primary is { At.IsKnown: true } primary ? primary : new Label(at, diagnostic.Primary?.Text);
        var (start, end) = Span(index, text, label);
        var message = label.Text ?? detail;
        if (HintOf(diagnostic) is { Length: > 0 } hint) message += "\n" + hint;

        var published = new JsonObject
        {
            ["range"] = index.Range(start, end),
            ["severity"] = severity,
            ["source"] = "lispish",
            ["message"] = message
        };
        if (code is not null) published["code"] = code;
        var related = diagnostic.Secondary.Where(l => l.At.IsKnown && l.Text is not null).Select(l =>
        {
            var (from, to) = Span(index, text, l);
            return (JsonNode)new JsonObject
            {
                ["location"] = new JsonObject { ["uri"] = uri, ["range"] = index.Range(from, to) },
                ["message"] = l.Text
            };
        }).ToArray();
        if (related.Length > 0) published["relatedInformation"] = new JsonArray(related);

        return new Finding(published, [.. diagnostic.Fixes.Select(f => new DocumentFix(f.Title, f.Confidence,
            [.. f.Edits.Select(e => (index.Offset(e.At), index.Offset(e.At) + e.Length, e.Text))]))]);
    }

    private static (int Start, int End) Span(TextIndex index, string text, Label label)
    {
        var start = index.Offset(label.At);
        var end = label.Length > 0 ? start + label.Length : Parser.EndOfExpression(text, start) ?? start + 1;
        return (start, Math.Clamp(end, start, text.Length));
    }

    // A hint that leads up to corrected code is shown with the code, as the terminal shows it.
    private static string? HintOf(Diagnostic diagnostic)
    {
        if (diagnostic.Hint is not { } hint || !hint.EndsWith(':') || diagnostic.Fixes is not [var fix, ..]) return diagnostic.Hint;
        return DiagnosticRenderer.Corrected(fix, diagnostic) is { } code
            ? hint + "\n    " + code.Replace("\n", "\n    ")
            : hint;
    }

    public static JsonObject Position(int line, int character) => new() { ["line"] = line, ["character"] = character };
}
