namespace Lispish.LanguageServer;

// Stretches of one text, such as those of which nothing is said. They are of lists, so any two nest or are apart, and
// only the outermost are kept, to be searched by where they start.
internal sealed class Spans
{
    private readonly List<TextRange> _outermost = [];

    public Spans()
    {
    }

    public Spans(IEnumerable<TextRange> spans)
    {
        foreach (var span in spans) Add(span);
    }

    public void Add(TextRange span)
    {
        if (Around(span) is not null) return;
        var at = After(span.Start - 1);
        var end = at;
        while (end < _outermost.Count && _outermost[end].End <= span.End) end++;
        _outermost.RemoveRange(at, end - at);
        _outermost.Insert(at, span);
    }

    /// <summary>The span that holds all of a range, or null.</summary>
    public TextRange? Around(TextRange range)
    {
        var at = After(range.Start) - 1;
        return at >= 0 && range.End <= _outermost[at].End ? _outermost[at] : null;
    }

    public bool Holds(TextRange range) => Around(range) is not null;

    /// <summary>Whether a span holds a range and starts before it, so that it is not the span itself that was asked of.</summary>
    public bool HoldsInside(TextRange range) => Around(range) is { } span && span.Start < range.Start;

    // The first span that starts after an offset.
    private int After(int offset)
    {
        var (low, high) = (0, _outermost.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_outermost[middle].Start <= offset) low = middle + 1;
            else high = middle;
        }

        return low;
    }
}
