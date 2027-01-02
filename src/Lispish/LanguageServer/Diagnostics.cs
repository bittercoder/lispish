using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>A way to put right what a diagnostic reports, as changes between offsets of the document.</summary>
internal sealed record DocumentFix(string Title, Confidence Confidence, IReadOnlyList<(int Start, int End, string Text)> Edits);

/// <summary>
/// Something found in a document: where, how much it matters, what is wrong and what to do about it. It is made into
/// JSON only when it is published.
/// </summary>
internal sealed record Finding(TextRange Range, int Severity, string? Code, string Message)
{
    public string? Hint { get; init; }

    /// <summary>Whether only strict mode reports it. A match that leaves out a case of a union is not counted.</summary>
    public bool IsOfStrictMode => Code is "strict" or "may-be-nil" or "nil-lookup" or "other-case";

    public IReadOnlyList<DocumentFix> Fixes { get; init; } = [];

    /// <summary>Other places that say something of it.</summary>
    public IReadOnlyList<(TextRange Range, string Message)> Related { get; init; } = [];

    /// <summary>All that was said, where it was more than a message and a hint, for a terminal to show.</summary>
    public Diagnostic? Whole { get; init; }

    /// <summary>The one line that says it without the source, where <see cref="Message"/> is only what is under the mark.</summary>
    public string? Detail { get; init; }

    public string? Headline => Whole?.Headline;

    public string? CardHint => Whole?.CardHint;

    /// <summary>What the parser raised, if the document does not parse.</summary>
    public ParseException? Parse { get; init; }

    public JsonObject ToJson(string uri, TextIndex index)
    {
        var published = new JsonObject
        {
            ["range"] = index.Range(Range.Start, Range.End),
            ["severity"] = Severity,
            ["source"] = "lispish",
            ["message"] = Hint is { Length: > 0 } hint ? Message + "\n" + hint : Message
        };
        if (Code is not null) published["code"] = Code;
        // The tags of the protocol: unnecessary and deprecated.
        if (Code == "unused") published["tags"] = new JsonArray(1);
        if (Code == "deprecated") published["tags"] = new JsonArray(2);
        if (Related.Count > 0)
            published["relatedInformation"] = new JsonArray([.. Related.Select(r => (JsonNode)new JsonObject
            {
                ["location"] = new JsonObject { ["uri"] = uri, ["range"] = index.Range(r.Range.Start, r.Range.End) },
                ["message"] = r.Message
            })]);
        return published;
    }
}

/// <summary>Turns what the parser finds wrong with a document, and what a runtime diagnostic says, into LSP diagnostics.</summary>
internal static class Diagnostics
{
    private const int Error = 1;

    // Kept by the text, as files that others require are asked of on every check.
    private static readonly ConditionalWeakTable<string, StrongBox<Finding?>> Unparsed = [];

    // The first thing that stops a text from parsing; null if it parses.
    public static Finding? FirstError(string text) =>
        Unparsed.GetValue(text, t => new(Of(t).FirstOrDefault(f => f.Severity == 1))).Value;

    public static List<Finding> Of(string text)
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
            result.Add(From(text, e.Diagnostic, at, e.Detail, Error, null) with { Parse = e });
        }

        return result;
    }

    /// <summary>
    /// A diagnostic made of a runtime one, whose places are in this text. The label is what is shown where the editor
    /// underlines, so the hint follows it, and other places are related information.
    /// </summary>
    public static Finding From(string text, Diagnostic diagnostic, SourcePosition at, string detail,
        int severity, string? code)
    {
        var index = new TextIndex(text);
        var label = diagnostic.Primary is { At.IsKnown: true } primary ? primary : new Label(at, diagnostic.Primary?.Text);
        var (start, end) = Span(index, text, label);
        return new Finding(new TextRange(start, end), severity, code, label.Text ?? detail)
        {
            Whole = diagnostic with { Primary = label },
            Detail = detail,
            Hint = HintOf(diagnostic),
            Related = Related(index, text, diagnostic),
            Fixes = [.. diagnostic.Fixes.Select(f => new DocumentFix(f.Title, f.Confidence,
                [.. f.Edits.Select(e => (index.Offset(e.At), index.Offset(e.At) + e.Length, e.Text))]))]
        };
    }

    /// <summary>The other places of a diagnostic that say something, as related information.</summary>
    public static IReadOnlyList<(TextRange Range, string Message)> Related(
        TextIndex index, string text, Diagnostic diagnostic) =>
        [.. diagnostic.Secondary.Where(l => l.At.IsKnown && l.Text is not null).Select(l =>
        {
            var (from, to) = Span(index, text, l);
            return (new TextRange(from, to), l.Text!);
        })];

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
