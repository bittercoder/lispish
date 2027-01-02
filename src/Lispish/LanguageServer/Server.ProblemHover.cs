using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

// A diagnostic's message is plain text, so the parts of a problem that it does not say are added to what is shown on
// hovering. Only a client is given them: the Playground has a card of its own for them.
internal sealed partial class Server
{
    private JsonNode? HoverWithProblems(JsonNode? parameters)
    {
        var hover = Hover(parameters);
        var uri = UriOf(parameters);
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var cursor = CursorOffset(index, parameters);
        System.Collections.Generic.List<Finding> here;
        try
        {
            here = [.. FindingsOf(uri, text)
                .Where(f => f.Severity <= Warning && f.Whole?.Expected is not null
                    && f.Range.Start <= cursor && cursor < f.Range.End)
                .OrderBy(f => f.Range.End - f.Range.Start)];
        }
        catch (Exception e)
        {
            Log($"problems of {uri} failed: {e}");
            return hover;
        }

        if (here.Count == 0) return hover;

        var said = string.Join("\n\n---\n\n", here.Select(InParts));
        if (hover?["contents"]?["value"] is { } about) said += "\n\n---\n\n" + (string)about!;
        return new JsonObject
        {
            ["contents"] = new JsonObject { ["kind"] = "markdown", ["value"] = said },
            ["range"] = hover?["range"]?.DeepClone() ?? index.Range(here[0].Range.Start, here[0].Range.End)
        };
    }

    private static string InParts(Finding finding)
    {
        var whole = finding.Whole!;
        var headline = whole.Headline ?? finding.Detail ?? finding.Message;
        var parts = new System.Collections.Generic.List<string>();
        if (headline != finding.Message) parts.Add($"**{AsMarkdown(headline)}**");
        if (whole.Text is { } more && more != headline) parts.Add(AsMarkdown(more));
        if (whole.Actual is { } actual) parts.Add("Found\n" + Fenced(actual));
        var intro = whole.Actual is null ? AsMarkdown(whole.ExpectedIntro) : "Wanted";
        parts.Add(intro + "\n" + Fenced(whole.Expected!));
        return string.Join("\n\n", parts);
    }

    private static string Fenced(string code)
    {
        var fence = "```";
        while (code.Contains(fence, StringComparison.Ordinal)) fence += "`";
        return $"{fence}lispish\n{code}\n{fence}";
    }

    // What is in backticks or on an indented line is code already.
    private static string AsMarkdown(string text) => string.Join('\n', text.Split('\n').Select(line =>
        line.StartsWith("    ", StringComparison.Ordinal) ? line : EscapedOutsideCode(line)));

    private static string EscapedOutsideCode(string line) => string.Join('`', line.Split('`').Select((part, i) =>
        i % 2 == 1 ? part : System.Text.RegularExpressions.Regex.Replace(part, @"[\\*_<>\[\]#]", @"\$&")));
}
