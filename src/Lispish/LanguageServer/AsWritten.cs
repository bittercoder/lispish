namespace Lispish.LanguageServer;

// A text that stops inside a list, map or set, with what it is missing put in. A form that the next definition shows to
// be unfinished is closed before that definition, so that the definition is not read as a part of it.
internal sealed class AsWritten
{
    private readonly List<(int At, int Length)> _added = [];
    private AsWritten(string text) => Text = text;

    public string Text { get; private set; }

    public static AsWritten Of(string text)
    {
        var closed = new AsWritten(text);
        var added = 0;
        foreach (var form in Syntax.Of(text).Top.Where(n => !n.Closed && n.End < text.Length))
        {
            var closers = "";
            for (var open = form; open is { Closed: false, IsContainer: true }; open = open.Children.LastOrDefault())
                closers = BracketPairs.CloserOf(open.Kind) + closers;
            if (closers.Length == 0) continue;
            closers += "\n";
            closed.Text = closed.Text.Insert(form.End + added, closers);
            closed._added.Add((form.End + added, closers.Length));
            added += closers.Length;
        }

        var whole = Brackets.Closed(closed.Text);
        if (whole != closed.Text) closed._added.Add((closed.Text.Length, whole.Length - closed.Text.Length));
        closed.Text = whole;
        return closed;
    }

    /// <summary>Whether a place in <see cref="Text"/> is before anything that moves it.</summary>
    public bool IsUnmoved(int offset) => _added.Count == 0 || offset <= _added[0].At;

    /// <summary>Whether a part of <see cref="Text"/> has a bracket that was put in, so it is of a form still open.</summary>
    public bool ReachesAdded(TextRange range) =>
        _added.Any(a => range.Start < a.At + a.Length && range.End > a.At);

    /// <summary>Where an offset of the text as it was written is in <see cref="Text"/>.</summary>
    public int Moved(int offset) => _added.Aggregate(offset, (moved, a) => moved >= a.At ? moved + a.Length : moved);

    /// <summary>Where an offset of <see cref="Text"/> is in the text as it was written.</summary>
    public int Written(int offset)
    {
        var written = offset;
        foreach (var (at, length) in _added)
            if (offset > at) written -= Math.Min(length, offset - at);
        return written;
    }
}
