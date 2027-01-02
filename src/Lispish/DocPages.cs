using System.Text;
using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>
/// A page of the documentation as plain Markdown, without what only the site's builder understands. The site serves
/// it, and <c>lispish doc</c> prints it.
/// </summary>
internal static partial class DocPages
{
    public static string Plain(string markdown)
    {
        var output = new List<string>();
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (Fence().Match(lines[i]) is not { Success: true } opening)
            {
                var line = Prose(lines[i]);
                // A line that held only markup leaves nothing behind.
                if (line.Length > 0 || lines[i].Trim().Length == 0) output.Add(line);
                continue;
            }

            var (indent, ticks, info) =
                (opening.Groups["indent"].Value, opening.Groups["ticks"].Value, opening.Groups["info"].Value.Trim());
            var body = new List<string>();
            while (++i < lines.Length && !(lines[i].Trim() is var end && end.StartsWith(ticks, StringComparison.Ordinal)
                       && end.Trim(ticks[0]).Length == 0))
                body.Add(lines[i]);

            if (info.StartsWith("compare ", StringComparison.Ordinal))
                Compare(output, info[8..].Trim() == "csharp" ? "C#" : "Clojure", info[8..].Trim(), body);
            else
            {
                output.Add(indent + ticks + (info is "lisp no-run" or "lisp show" ? "lisp" : info));
                output.AddRange(body);
                output.Add(indent + ticks);
            }
        }

        return Blank().Replace(string.Join('\n', output), "\n\n").Trim('\n') + "\n";
    }

    // The two sides of each row, one after the other, as there is no room to set them side by side.
    private static void Compare(List<string> output, string name, string language, List<string> body)
    {
        foreach (var row in string.Join('\n', body).Split("\n===\n"))
        {
            var sides = row.Split("\n---\n");
            if (sides.Length != 2) continue;
            output.AddRange([$"{name}:", "", $"```{language}", sides[0].Trim('\n'), "```", "",
                "Lispish:", "", "```lisp", sides[1].Trim('\n'), "```", ""]);
        }
    }

    // Outside code spans, HTML becomes the Markdown for it where there is one, and is dropped where there is not.
    private static string Prose(string line)
    {
        if (line.StartsWith('#')) line = Attributes().Replace(line, "");
        if (!line.Contains('<')) return line;

        var parts = line.Split('`');
        var result = new StringBuilder();
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) result.Append('`');
            result.Append(i % 2 == 0 ? Html(parts[i]) : parts[i]);
        }

        return result.ToString();
    }

    private static string Html(string text)
    {
        text = Comment().Replace(text, "");
        text = Drawing().Replace(text, "");
        text = Anchor().Replace(text, m =>
            $"[{m.Groups["text"].Value}]({Regex.Replace(m.Groups["url"].Value, @"\.html(?=#|$)", ".md")}) ");
        text = Heading().Replace(text, m => new string('#', int.Parse(m.Groups["level"].Value)) + " ");
        text = text.Replace("<li>", "- ").Replace("<code>", "`").Replace("</code>", "`")
            .Replace("<summary>Definition</summary>", "Definition:");
        var stripped = Tag().Replace(text, "");
        return stripped == text ? text : stripped.Trim();
    }

    [GeneratedRegex(@"^(?<indent>\s*)(?<ticks>`{3,}|~{3,})(?<info>[^`]*)$")]
    private static partial Regex Fence();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex Blank();

    [GeneratedRegex(@"\s*\{[#.][^{}]*\}\s*$")]
    private static partial Regex Attributes();

    [GeneratedRegex("<!--.*?-->")]
    private static partial Regex Comment();

    [GeneratedRegex("<(svg|button)\\b.*?</\\1>")]
    private static partial Regex Drawing();

    [GeneratedRegex("<a\\b[^>]*?href=\"(?<url>[^\"]*)\"[^>]*>(?<text>.*?)</a>")]
    private static partial Regex Anchor();

    [GeneratedRegex("<h(?<level>[1-6])\\b[^>]*>")]
    private static partial Regex Heading();

    [GeneratedRegex(@"</?[a-zA-Z][a-zA-Z0-9-]*(\s[^<>]*)?/?>")]
    private static partial Regex Tag();
}
