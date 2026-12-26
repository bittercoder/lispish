namespace Lispish;

/// <summary>Shows a long list or sequence a page at a time, remembering where it got to.</summary>
internal sealed class ReplPager(TextWriter output, bool color, Evaluator evaluator, Action<Display>? showDisplay = null)
{
    private const int PageSize = 50;

    private ISequence? _rest; // what has not been shown of the last long result
    private int _shown;

    /// <summary>Writes a value, with a display of it given to showDisplay (or its plain text, where that is not), or its first page if it is a list or sequence too long to show at once.</summary>
    public void Show(SExprBase value)
    {
        if (evaluator.DisplayOf(value) is { } display)
        {
            _rest = null; // what was shown last is no longer what (more) continues
            if (showDisplay is null) output.WriteLine(display.PlainText);
            else showDisplay(display);
            return;
        }

        if (value is not ISequence sequence || !Sequences.IsSequence(value))
        {
            WriteSource(value.ToSyntax());
            return;
        }

        var (items, rest) = Take(sequence);
        if (rest is null)
        {
            // Short enough to show whole. Descriptions of .NET members and types get a line each.
            WriteSource(items.Count > 0 && items.All(Evaluator.IsDescription)
                ? "(" + Join(items) + ")"
                : value.ToSyntax());
            return;
        }

        (_rest, _shown) = (rest, 0);
        Write("(", items, rest);
    }

    public void ShowCode(SExprBase code) => WriteSource(PrettyPrinter.Print(code, evaluator.EditingForms));

    public void ShowMore()
    {
        if (_rest is not { } sequence)
        {
            output.WriteLine("Nothing more to show.");
            return;
        }

        _rest = null; // so that a failure while reading the page ends it
        var (items, rest) = Take(sequence);
        _rest = rest;
        Write(" ", items, rest);
    }

    private void WriteSource(string text) => output.WriteLine(color ? Highlighter.Render(text, 0, evaluator.EditingForms) : text);

    // The next page of items, and what follows them, or null if nothing does. Finding that out reads one item more.
    private static (List<SExprBase> Items, ISequence? Remaining) Take(ISequence sequence)
    {
        var items = new List<SExprBase>(PageSize);
        while (sequence.TryUncons(out var first, out var rest))
        {
            if (items.Count == PageSize) return (items, sequence);
            items.Add(first);
            sequence = rest;
        }

        return (items, null);
    }

    private void Write(string start, List<SExprBase> items, ISequence? rest)
    {
        _shown += items.Count;
        WriteSource(start + Join(items) + (rest is null ? ")" : ""));
        if (rest is not null)
            WriteSource($"; {_shown} shown, more to come. Type (more) for the next page.");
    }

    private static string Join(List<SExprBase> items) => string.Join(
        items.All(Evaluator.IsDescription) ? "\n " : " ", items.Select(item => item.ToSyntax()));
}
