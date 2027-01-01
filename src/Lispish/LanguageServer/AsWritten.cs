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
                closers = Closer(open.Kind) + closers;
            if (closers.Length == 0) continue;
            closers += "\n";
            closed.Text = closed.Text.Insert(form.End + added, closers);
            closed._added.Add((form.End + added, closers.Length));
            added += closers.Length;
        }

        closed.Text = Brackets.Closed(closed.Text);
        return closed;
    }

    /// <summary>Whether anything was put in before the end, which moves the lines after it.</summary>
    public bool Moved => _added.Count > 0;

    /// <summary>Where an offset of <see cref="Text"/> is in the text as it was written.</summary>
    public int Written(int offset)
    {
        var written = offset;
        foreach (var (at, length) in _added)
            if (offset > at) written -= Math.Min(length, offset - at);
        return written;
    }

    private static char Closer(NodeKind kind) => kind switch
    {
        NodeKind.List => ')',
        NodeKind.Vector => ']',
        _ => '}'
    };
}
