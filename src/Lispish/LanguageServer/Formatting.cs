using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

internal static class Formatting
{
    /// <summary>One edit that replaces the whole text, or none if it is already formatted or does not parse.</summary>
    public static JsonArray Edits(string text, FormRegistry forms)
    {
        string formatted;
        try
        {
            formatted = Formatter.Format(text, null, forms);
        }
        catch (ParseException)
        {
            return [];
        }

        if (formatted == text) return [];
        return
        [
            new JsonObject
            {
                ["range"] = new JsonObject { ["start"] = Diagnostics.Position(0, 0), ["end"] = EndOf(text) },
                ["newText"] = formatted
            }
        ];
    }

    /// <summary>
    /// Edits that format the complete top-level forms that a range touches and nothing else. Each form is formatted on its
    /// own, as the formatter does for a whole document, and only the stretch that differs is replaced.
    /// </summary>
    public static JsonArray RangeEdits(string text, int start, int end, FormRegistry forms)
    {
        var result = new JsonArray();
        var index = new TextIndex(text);
        var touched = Syntax.Of(text).Top.Where(n => n.IsContainer && n.Closed
            && n.Start <= Math.Max(end, start) && n.End >= start && (n.End > start || start == end)).ToList();
        if (touched.Count == 0) return result;
        var (from, to) = (touched[0].Start, touched[^1].End);
        var old = text[from..to];
        string formatted;
        try
        {
            formatted = Formatter.Format(old, null, forms, SourceReading.At(text, from)).TrimEnd('\n', '\r');
        }
        catch (ParseException)
        {
            return result;
        }

        var prefix = 0;
        while (prefix < old.Length && prefix < formatted.Length && old[prefix] == formatted[prefix]) prefix++;
        var suffix = 0;
        while (suffix < old.Length - prefix && suffix < formatted.Length - prefix
            && old[^(suffix + 1)] == formatted[^(suffix + 1)]) suffix++;
        if (prefix == old.Length && prefix == formatted.Length) return result;
        result.Add(new JsonObject
        {
            ["range"] = index.Range(from + prefix, to - suffix),
            ["newText"] = formatted[prefix..(formatted.Length - suffix)]
        });
        return result;
    }

    /// <summary>
    /// The edit that indents the line the cursor is on, just after a newline was typed, as the formatter would lay it out:
    /// the form around the cursor is completed with a placeholder where the next thing goes, closed if it is still open, and
    /// formatted, and the placeholder's indentation is used. None inside a string or comment.
    /// </summary>
    public static JsonArray IndentEdits(string text, int offset, FormRegistry forms)
    {
        if (!Formatter.CanFormat(text)) return [];
        var readers = SourceReaders.Of(text);
        var syntax = Syntax.Of(text);
        var lineStart = text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1;
        if (offset == 0 || offset < lineStart) lineStart = 0;
        var blank = lineStart;
        while (blank < offset && text[blank] is ' ' or '\t') blank++;
        if (blank != offset) return []; // the cursor is not at the start of a line's text
        if (syntax.Comments.Any(c => c.Start < offset && offset < c.End) || StringContains(syntax.Top, offset)) return [];

        var form = syntax.Top.FirstOrDefault(n => n.IsContainer && n.Start < offset && (offset < n.End || !n.Closed && offset <= n.End));
        var indent = "";
        if (form is not null)
        {
            const string marker = "lispish-cursor-marker";
            // A map needs a value for the key that the placeholder is where a key goes.
            var formatted = WithPlaceholder(marker)
                ?? (syntax.Around(offset)?.Kind == NodeKind.Braces ? WithPlaceholder(marker + " nil") : null);
            if (formatted is null) return [];

            // The form up to the cursor, a placeholder, the rest of the form, and brackets for what is left open.
            string? WithPlaceholder(string placeholder)
            {
                var after = text[offset..form.End];
                var snippet = text[form.Start..offset] + placeholder
                    + (after.Length > 0 && !char.IsWhiteSpace(after[0]) && !BracketPairs.IsCloser(after[0]) ? " " : "") + after;
                if (!form.Closed) snippet += Closers(Syntax.Of(snippet));
                try
                {
                    return Formatter.Format(snippet, null, forms, readers.At(form.Start));
                }
                catch (ParseException)
                {
                    return null;
                }
            }

            var line = formatted.Split('\n').FirstOrDefault(l => l.Contains(marker));
            if (line is null) return [];
            var formColumn = form.Start - (form.Start == 0 ? 0 : text.LastIndexOf('\n', form.Start - 1) + 1);
            indent = new string(' ', line.IndexOf(marker, StringComparison.Ordinal) + formColumn);
        }

        if (text[lineStart..offset] == indent) return [];
        return
        [
            new JsonObject
            {
                ["range"] = new TextIndex(text).Range(lineStart, offset),
                ["newText"] = indent
            }
        ];
    }

    /// <summary>The edit that formats a top-level form whose closing bracket was just typed at the offset, else none.</summary>
    public static JsonArray ClosingEdits(string text, int offset, FormRegistry forms) =>
        offset > 0 && BracketPairs.IsCloser(text[offset - 1]) && Syntax.Of(text).Top.Any(n => n.IsContainer && n.Closed && n.End == offset)
            ? RangeEdits(text, offset - 1, offset - 1, forms)
            : [];

    private static bool StringContains(List<Node> nodes, int offset) =>
        nodes.Any(n => n.Kind == NodeKind.String ? n.Start < offset && offset < n.End
            : n.IsContainer && n.Start < offset && offset <= n.End && StringContains(n.Children, offset));

    // The brackets that close what is still open at the end of the text.
    private static string Closers(Syntax syntax)
    {
        var closers = "";
        for (var level = syntax.Top; level.LastOrDefault(n => n.IsContainer) is { Closed: false } open; level = open.Children)
            closers = BracketPairs.CloserOf(open.Kind) + closers;
        return closers;
    }

    private static JsonObject EndOf(string text)
    {
        var line = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            // A lone \r, \n or \r\n each ends a line.
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            else if (text[i] is not ('\r' or '\n')) continue;
            line++;
            start = i + 1;
        }

        return Diagnostics.Position(line, text.Length - start);
    }
}
