namespace Lispish.Playground;

/// <summary>A run of source text to be shown one way, named by a CSS class.</summary>
public sealed record HighlightSpan(int Start, int Length, string Class);

public static class Highlighting
{
    /// <summary>
    /// The parts of the text that are not plain, in order, as the terminal colours them. The classes are head, string,
    /// comment, unmatched, bracket1, bracket2, bracket3 and type.
    /// </summary>
    public static IReadOnlyList<HighlightSpan> Spans(string source)
    {
        var styles = Highlighter.Classify(source);
        var spans = new List<HighlightSpan>();
        for (var i = 0; i < styles.Length;)
        {
            var (start, style) = (i, styles[i]);
            while (i < styles.Length && styles[i] == style) i++;
            if (style != Style.Plain)
                spans.Add(new HighlightSpan(start, i - start,
                    style == Style.Text ? "string" : style.ToString().ToLowerInvariant()));
        }

        return spans;
    }
}
