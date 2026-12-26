namespace Lispish.LanguageServer;

// Stretches of one text, such as those of which nothing is said. They are of lists, so any two nest or are apart, and
// only the outermost are kept, to be searched by where they start.
internal sealed class Spans
{
    private readonly List<TextRange> _outermost = [];
    private readonly HashSet<int> _forms = []; // where those that are a whole form start

    public Spans()
    {
    }

    public Spans(IEnumerable<TextRange> spans)
    {
        foreach (var span in spans) Add(span);
    }

    /// <param name="span">A whole form, or else what is after the head of one.</param>
    public void Add(TextRange span, bool wholeForm = true)
    {
        if (Around(span) is not null) return;
        if (wholeForm) _forms.Add(span.Start);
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

    /// <summary>Whether a span that <see cref="Around"/> gave is a whole form, which its own name is written in.</summary>
    public bool IsForm(TextRange span) => _forms.Contains(span.Start);

    /// <summary>Whether a span holds a range, other than the form that the span is.</summary>
    public bool HoldsInside(TextRange range) =>
        Around(range) is { } span && !(span.Start == range.Start && IsForm(span));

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
