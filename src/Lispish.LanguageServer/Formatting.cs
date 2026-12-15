using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

internal static class Formatting
{
    /// <summary>One edit that replaces the whole text, or none if it is already formatted or does not parse.</summary>
    public static JsonArray Edits(string text)
    {
        string formatted;
        try
        {
            formatted = Formatter.Format(text);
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
    public static JsonArray RangeEdits(string text, int start, int end)
    {
        var result = new JsonArray();
        var index = new TextIndex(text);
        var forms = Syntax.Of(text).Top.Where(n => n.Kind == NodeKind.List && n.Closed
            && n.Start <= Math.Max(end, start) && n.End >= start && (n.End > start || start == end)).ToList();
        if (forms.Count == 0) return result;
        var (from, to) = (forms[0].Start, forms[^1].End);
        var old = text[from..to];
        string formatted;
        try
        {
            formatted = Formatter.Format(old).TrimEnd('\n', '\r');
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
