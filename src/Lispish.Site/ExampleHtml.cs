using System.Net;
using System.Text;
using Lispish.Playground;

namespace Lispish.Site;

/// <summary>
/// An example as the browser shows it once it has been run, written out when the site is built. The markup is what
/// lispish-example.js makes from what the runtime says, so that the page is right before the runtime has loaded.
/// </summary>
internal static class ExampleHtml
{
    // The same names as highlight.js gives the characters that draw a frame.
    private static readonly Dictionary<char, string> Frame =
        new() { ['│'] = "v", ['─'] = "h", ['┌'] = "tl", ['╭'] = "arc", ['╰'] = "bl" };

    /// <summary>The code with the parts that are not plain in spans of their class.</summary>
    public static string Code(string source) => Segments(source, Highlighting.Spans(source), plain: WebUtility.HtmlEncode,
        coloured: (text, cls) => $"<span class=\"lispish-{cls}\">{WebUtility.HtmlEncode(text)}</span>");

    /// <summary>What was shown, or an empty string if it was nothing.</summary>
    public static string Output(IEnumerable<PlaygroundOutput> shown)
    {
        var lines = new List<(string Kind, StringBuilder Text, string Html, string? Id)>();
        foreach (var output in shown)
        {
            if (output.Kind == OutputKind.Clear)
            {
                lines.Clear();
            }
            else if (output.Kind == OutputKind.Printed)
            {
                // Printed text comes in pieces, which are not lines.
                if (lines.Count > 0 && lines[^1].Kind == "printed") lines[^1].Text.Append(output.Text);
                else lines.Add(("printed", new StringBuilder(output.Text), "", null));
            }
            else
            {
                if (lines.Count > 0 && lines[^1] is { Kind: "printed" } last && !EndsWithNewline(last.Text))
                    lines.Add(("break", new StringBuilder(), "\n", null)); // between the pieces, as a text node is in the page

                // What is shown with an id that was shown before takes its place, as in the page.
                var line = (output.Kind.ToString().ToLowerInvariant(), new StringBuilder(), Line(output), output.UpdateId);
                var earlier = output.UpdateId is null ? -1 : lines.FindIndex(l => l.Id == output.UpdateId);
                if (earlier >= 0) lines[earlier] = line;
                else lines.Add(line);
            }
        }

        if (lines.Count == 0) return "";
        var html = new StringBuilder("<pre class=\"lispish-output\" aria-label=\"Output\">");
        foreach (var (kind, text, line, _) in lines)
            html.Append(kind == "printed"
                ? $"<span class=\"lispish-printed\">{WebUtility.HtmlEncode(text.ToString())}</span>"
                : line);
        return html.Append("</pre>").ToString();
    }

    private static bool EndsWithNewline(StringBuilder text) => text.Length > 0 && text[^1] == '\n';

    // What outputLine in lispish-editor.js makes, and for rich output visualElement in lispish-visuals.js.
    private static string Line(PlaygroundOutput output)
    {
        var kind = output.Kind.ToString().ToLowerInvariant();
        var id = output.UpdateId is null ? "" : $" data-update-id=\"{WebUtility.HtmlEncode(output.UpdateId)}\"";
        if (output.Kind == OutputKind.Rich && output.MediaType is { } mime and not "text/plain"
            && output.Bundle.TryGetValue(mime, out var payload))
        {
            // The page shows the plain text, which a reader without JavaScript keeps; the payload is only for drawing.
            var data = output.Text == payload ? "" : $" data-payload=\"{WebUtility.HtmlEncode(payload)}\"";
            var shown = output.Text;
            return $"<pre class=\"lispish-visual\" data-mime=\"{WebUtility.HtmlEncode(mime)}\"{data}{id}>{(shown.StartsWith('\n') ? "\n" : "")}{WebUtility.HtmlEncode(shown)}</pre>"; // a parser drops the first newline of a pre
        }

        if (output.Spans.Count == 0)
            return $"<span class=\"lispish-{kind}\"{id}>{WebUtility.HtmlEncode(output.Text)}\n</span>";

        var body = Segments(output.Text, output.Spans,
            plain: text => $"<span>{Ruled(text)}</span>",
            coloured: (text, cls) => $"<span class=\"lispish-{cls}\">{Ruled(text)}</span>");
        return $"<span class=\"lispish-{kind} lispish-framed\">{body}\n</span>";
    }

    private static string Ruled(string text)
    {
        var html = new StringBuilder();
        var plain = new StringBuilder();
        foreach (var c in text)
        {
            if (!Frame.TryGetValue(c, out var name))
            {
                plain.Append(c);
                continue;
            }

            html.Append(WebUtility.HtmlEncode(plain.ToString())).Append(
                $"<span class=\"lispish-rule lispish-rule-{name}\">{c}</span>");
            plain.Clear();
        }

        return html.Append(WebUtility.HtmlEncode(plain.ToString())).ToString();
    }

    // The same as segments in highlight.js.
    private static string Segments(string text, IReadOnlyList<HighlightSpan> spans,
        Func<string, string> plain, Func<string, string, string> coloured)
    {
        var html = new StringBuilder();
        var done = 0;
        foreach (var (start, length, cls) in spans)
        {
            if (start >= text.Length) break;
            if (start > done) html.Append(plain(text[done..start]));
            done = Math.Min(start + length, text.Length);
            html.Append(coloured(text[start..done], cls));
        }

        if (done < text.Length) html.Append(plain(text[done..]));
        return html.ToString();
    }
}
