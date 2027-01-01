namespace Lispish;

/// <summary>
/// Code as it was written, for <see cref="Formatter"/>. Unlike <see cref="Parser"/>, it keeps comments, line breaks
/// and the spelling of every token. It expects text that <see cref="Parser"/> accepts.
/// </summary>
internal sealed class SyntaxNode
{
    public enum Kind { Atom, List, Prefix, LineComment, BlockComment }

    public required Kind Type { get; init; }

    /// <summary>The commas before this node that follow the node before it on its line, such as ",".</summary>
    public string CommasAfterPrevious { get; private set; } = "";

    /// <summary>The commas before this node on its own line.</summary>
    public string CommasBefore { get; private set; } = "";

    /// <summary>All the commas before this node.</summary>
    public string Commas => CommasAfterPrevious + CommasBefore;

    /// <summary>The commas after a list's last item, before what closes it.</summary>
    public string CommasAtEnd { get; private set; } = "";

    /// <summary>The commas after the last node of a text.</summary>
    public string CommasAtEndOfText { get; private set; } = "";

    /// <summary>The token or comment; for a prefix, its characters; for a list, what opens it: ( [ { or #{.</summary>
    public string Text { get; init; } = "";

    /// <summary>A list's items, or what a prefix applies to (after any comments between them).</summary>
    public List<SyntaxNode> Children { get; } = [];

    /// <summary>How many line breaks come before this node, since whatever precedes it.</summary>
    public int Breaks { get; init; }

    /// <summary>The spaces before this node, when there are no line breaks.</summary>
    public string Gap { get; init; } = "";

    /// <summary>A list written with ( ), which may be a call, rather than a vector, map or set.</summary>
    public bool IsParenthesised => Type == Kind.List && Text == "(";

    public string Closer => BracketPairs.CloserText(Text[^1]);

    public static List<SyntaxNode> Read(string text, SourceReaders readers)
    {
        var position = 0;
        var nodes = new List<SyntaxNode>();
        while (true)
        {
            var node = ReadNode(text, readers, ref position, out var commas);
            if (node is not null)
            {
                nodes.Add(node);
                continue;
            }

            // Without a node, this was a closing bracket that nothing opened, or the end.
            if (nodes.Count > 0) nodes[^1].CommasAtEndOfText += commas;
            if (position >= text.Length) return nodes;
        }
    }

    // The next node, or null at a closing bracket (which is consumed) or the end, with the commas before that.
    private static SyntaxNode? ReadNode(string text, SourceReaders readers, ref int position, out string commasHere)
    {
        var (start, breaks) = (position, 0);
        var (first, last, all) = (0, 0, 0); // commas before the first line break, after the last, and in all
        for (; position < text.Length && readers.At(position).IsBlank(text[position]); position++)
        {
            if (text[position] == '\n') (breaks, last) = (breaks + 1, 0);
            else if (text[position] == ',')
            {
                all++;
                if (breaks == 0) first++;
                else last++;
            }
        }

        var gap = breaks > 0 || first > 0 ? "" : text[start..position];
        commasHere = new string(',', all);
        if (position >= text.Length) return null;
        var (after, before) = (new string(',', first), new string(',', last));

        start = position;
        var opener = text.AsSpan(position) switch
        {
            ['#', '{', ..] => "#{",
            [var bracket, ..] when BracketPairs.IsOpener(bracket) => BracketPairs.OpenerText(bracket),
            _ => null
        };
        if (opener is not null)
        {
            position += opener.Length;
            var list = new SyntaxNode
                { Type = Kind.List, Text = opener, Breaks = breaks, Gap = gap, CommasAfterPrevious = after, CommasBefore = before };
            string commas;
            while (ReadNode(text, readers, ref position, out commas) is { } item) list.Children.Add(item);
            list.CommasAtEnd = commas;
            return list;
        }

        if (BracketPairs.IsCloser(text[position]))
        {
            position++;
            return null;
        }

        if (PrefixLength(text, position, readers.At(position)) is var length and > 0)
        {
            position += length;
            var prefix = new SyntaxNode
            {
                Type = Kind.Prefix, Text = text[start..position], Breaks = breaks, Gap = gap, CommasAfterPrevious = after,
                CommasBefore = before
            };
            while (ReadNode(text, readers, ref position, out _) is { } inner)
            {
                prefix.Children.Add(inner);
                if (inner.Type is not (Kind.LineComment or Kind.BlockComment)) break;
            }

            return prefix;
        }

        var type = Kind.Atom;
        switch (text[position])
        {
            case ';':
            case '#' when Scanning.StartsShebang(text, position):
                var end = text.IndexOf('\n', position);
                position = end < 0 ? text.Length : end;
                return new SyntaxNode
                {
                    Type = Kind.LineComment, Text = text[start..position].TrimEnd(), Breaks = breaks, Gap = gap,
                    CommasAfterPrevious = after, CommasBefore = before
                };
            case '#' when position + 1 < text.Length && text[position + 1] == '|':
                position = Scanning.EndOfBlockComment(text, position);
                type = Kind.BlockComment;
                break;
            case '"':
                for (position++; text[position] != '"'; position++)
                    if (text[position] == '\\') position++;
                position++;
                break;
            default:
                // A character may be of a delimiter, as \( is, so step over that first.
                if (Scanning.CharacterPrefix(text.AsSpan(position)) is var character and > 0) position += character + 1;
                position = Scanning.EndOfName(text, start, position, Scanning.Delimiters);
                break;
        }

        return new SyntaxNode
        {
            Type = type, Text = text[start..position], Breaks = breaks, Gap = gap, CommasAfterPrevious = after,
            CommasBefore = before
        };
    }

    // #'f reads as f, and a list may start with a marker, as #( does.
    private static int PrefixLength(string text, int position, ILispReader reader) => text.AsSpan(position) switch
    {
        ['#', '\'', ..] => 2,
        _ => reader.ListMarkerAt(text, position) is { Length: > 0 } marker ? marker.Length : reader.PrefixLength(text, position)
    };
}
