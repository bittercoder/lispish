namespace Lispish.Rewrite;

/// <summary>
/// Moves continuation lines that were aligned with something the edits move, and places the line breaks that the edits
/// put in.
/// </summary>
internal sealed class Indentation
{
    private readonly string _code;
    private readonly List<Edit> _edits;
    private readonly IReadOnlyList<Node> _nodes;
    private readonly IReadOnlyList<Span> _comments;
    private readonly Dictionary<int, int> _moved = [];

    private Indentation(string code, IReadOnlyList<Node> nodes, IReadOnlyList<Span> comments, IEnumerable<Edit> edits) =>
        (_code, _nodes, _comments, _edits) = (code, nodes, comments, Edits.InOrder(edits).ToList());

    public static List<Edit> Apply(
        string code, IReadOnlyList<Node> nodes, IReadOnlyList<Span> comments, IEnumerable<Edit> edits) =>
        new Indentation(code, nodes, comments, edits).Run();

    private List<Edit> Run()
    {
        var indents = new List<Edit>();
        for (var start = 0; start < _code.Length; start = NextLine(start))
        {
            var first = start;
            while (first < _code.Length && _code[first] is ' ' or '\t') first++;
            if (start == 0 || first >= _code.Length || _code[first] is '\r' or '\n') continue;
            if (IsReplaced(start) || IsInsideText(start)) continue;
            if (Innermost(first) is not { } open) continue;

            var column = first - start;
            var aligned = open.Children.LastOrDefault(c => c.Start < start && Column(c.Start) == column && !IsTakenOut(c));
            var by = aligned is not null
                ? NewColumn(aligned.Start) - column
                : NewColumn(open.Start) - Column(open.Start);
            if (by == 0) continue;
            _moved[start] = by;
            indents.Add(Edit.Replace(start, first, Category.Indent, new string(' ', Math.Max(0, column + by))));
        }

        var resolved = _edits.Select(edit => edit with
        {
            Pieces = [.. edit.Pieces.Select(p => p is NewLine line ? new Insert("\n" + Indent(line)) : p)]
        });
        return [.. Edits.InOrder(resolved.Concat(indents))];
    }

    private string Indent(NewLine line) => new(' ', NewColumn(line.Anchor) + 2);

    private int NextLine(int start)
    {
        var end = _code.IndexOf('\n', start);
        return end < 0 ? _code.Length : end + 1;
    }

    private int Column(int offset) => offset - (offset == 0 ? 0 : _code.LastIndexOf('\n', offset - 1) + 1);

    private bool IsReplaced(int lineStart) => _edits.Any(e => e.Start < lineStart && lineStart <= e.End);

    private bool IsTakenOut(Node node) =>
        _edits.Any(e => e.Pieces.Count == 0 && e.Start <= node.Start && node.End <= e.End);

    private bool IsInsideText(int lineStart) =>
        _comments.Any(c => c.Start < lineStart && lineStart < c.End)
        || _nodes.Any(n => Holds(n, lineStart) is { Kind: NodeKind.String });

    private static Node? Holds(Node node, int offset)
    {
        if (offset <= node.Start || offset >= node.End) return null;
        return node.Children.Select(c => Holds(c, offset)).FirstOrDefault(c => c is not null) ?? node;
    }

    private Node? Innermost(int offset)
    {
        var found = _nodes.Select(n => Holds(n, offset)).FirstOrDefault(n => n is not null);
        return found is { Kind: not (NodeKind.Atom or NodeKind.String or NodeKind.Character) } ? found : null;
    }

    // Where the column of something ends up, given the edits before it on its line and how that line has moved.
    private int NewColumn(int offset)
    {
        var line = offset == 0 ? 0 : _code.LastIndexOf('\n', offset - 1) + 1;
        while (line > 0 && IsReplaced(line)) line = _code.LastIndexOf('\n', line - 2) + 1;

        var column = _moved.GetValueOrDefault(line);
        var at = line;
        foreach (var edit in _edits.Where(e => e.Start >= line && e.End <= offset))
        {
            column += edit.Start - at;
            foreach (var piece in edit.Pieces)
                column = piece switch
                {
                    Insert insert => After(column, insert.Text),
                    Move move => After(column, _code[move.Start..move.End]),
                    NewLine broken => NewColumn(broken.Anchor) + 2,
                    _ => column
                };
            at = edit.End;
        }

        return column + offset - at;
    }

    private static int After(int column, string text)
    {
        var last = text.LastIndexOf('\n');
        return last < 0 ? column + text.Length : text.Length - last - 1;
    }
}
