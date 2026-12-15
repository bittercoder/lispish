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
