using System.Text;

namespace Lispish.Rewrite;

/// <summary>Lispish inside another file: its text, and where each character of it is written there.</summary>
internal sealed class Embedded
{
    private readonly StringBuilder _code = new();
    private readonly List<Span> _from = [];
    private readonly List<Span> _holes = [];
    private readonly Func<string, string> _escape;
    private int _end;

    public Embedded(int start, Func<string, string>? escape = null) => (_end, _escape) = (start, escape ?? (s => s));

    public string Code => _code.ToString();

    public void Add(char character, int start, int end)
    {
        _code.Append(character);
        _from.Add(new Span(start, end));
        _end = end;
    }

    /// <summary>Text computed by the host, which stands as a name and is not to be edited.</summary>
    public void AddHole(int start, int end)
    {
        var name = $"__hole{_holes.Count}";
        _holes.Add(new Span(_code.Length, _code.Length + name.Length));
        foreach (var c in name) Add(c, start, end);
    }

    /// <summary>
    /// Rewrites the code, adding the edits and notes to those of the host file. Returns false, adding no edits, if the
    /// code cannot be read or an edit would fall inside a hole.
    /// </summary>
    public bool Rewrite(Options options, bool commonLisp, List<Edit> edits, List<Note> notes,
        Func<Rewritten, bool>? accept = null, bool partial = false)
    {
        var code = Code;
        Rewritten rewritten;
        try
        {
            rewritten = Rewriter.Rewrite(code, options, commonLisp, partial);
        }
        catch (ReadException e)
        {
            Report(notes, e.Offset, $"not read ({e.Message})");
            return false;
        }

        if (accept is not null && !accept(rewritten)) return false;
        foreach (var note in rewritten.Notes) Report(notes, note.Offset, note.Message);
        if (rewritten.Edits.Any(e => SplitsHole(e.Start) || SplitsHole(e.End)))
        {
            Report(notes, 0, "an edit would fall inside a hole");
            return false;
        }

        edits.AddRange(rewritten.Edits.Select(Translate));
        return true;
    }

    public void Report(List<Note> notes, int offset, string message) => notes.Add(new Note(Start(offset), message));

    private bool SplitsHole(int at) => _holes.Any(h => h.Start < at && at < h.End);

    private int Start(int at) => at < _from.Count ? _from[at].Start : _end;

    private Edit Translate(Edit edit)
    {
        var start = Start(edit.Start);
        var end = edit.End > edit.Start ? _from[edit.End - 1].End : start;
        var pieces = edit.Pieces.Select(piece => piece switch
        {
            Insert insert => new Insert(_escape(insert.Text)),
            Move move => new Move(_from[move.Start].Start, _from[move.End - 1].End),
            _ => piece
        });
        return edit with { Start = start, End = end, Pieces = [.. pieces] };
    }
}
