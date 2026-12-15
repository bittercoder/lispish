namespace Lispish;

/// <summary>
/// Code as it was written, for <see cref="Formatter"/>. Unlike <see cref="Parser"/>, it keeps comments, line breaks
/// and the spelling of every token. It expects text that <see cref="Parser"/> accepts.
/// </summary>
internal sealed class SyntaxNode
{
    public enum Kind { Atom, List, Prefix, LineComment, BlockComment }

    public required Kind Type { get; init; }

    /// <summary>The token or comment; for a prefix, its characters; empty for a list.</summary>
    public string Text { get; init; } = "";

    /// <summary>A list's items, or what a prefix applies to (after any comments between them).</summary>
    public List<SyntaxNode> Children { get; } = [];

    /// <summary>How many line breaks come before this node, since whatever precedes it.</summary>
    public int Breaks { get; init; }

    /// <summary>The spaces before this node, when there are no line breaks.</summary>
    public string Gap { get; init; } = "";

    public static List<SyntaxNode> Read(string text)
    {
        var position = 0;
        var nodes = new List<SyntaxNode>();
        while (ReadNode(text, ref position) is { } node) nodes.Add(node);
        return nodes;
    }

    // The next node, or null at a ')' (which is consumed) or the end.
    private static SyntaxNode? ReadNode(string text, ref int position)
    {
        var (start, breaks) = (position, 0);
        for (; position < text.Length && char.IsWhiteSpace(text[position]); position++)
            if (text[position] == '\n') breaks++;
        var gap = breaks > 0 ? "" : text[start..position];
        if (position >= text.Length) return null;

        start = position;
        switch (text[position])
        {
            case ')':
                position++;
                return null;
            case '(':
                position++;
                var list = new SyntaxNode { Type = Kind.List, Breaks = breaks, Gap = gap };
                while (ReadNode(text, ref position) is { } item) list.Children.Add(item);
                return list;
            case '\'' or '`' or ',':
            case '#' when position + 1 < text.Length && text[position + 1] == '\'': // #'f reads as f
            case '#' when position + 1 < text.Length && text[position + 1] == '(': // #(1 2) is a vector
            case '#' when position + 2 < text.Length && text[position + 1] is 'C' or 'c' && text[position + 2] == '(': // #C(1 2)
                position += text[position] is ',' && position + 1 < text.Length && text[position + 1] == '@' ? 2
                    : text[position] == '#' ? (text[position + 1] == '(' ? 1 : 2) // #, or #' and #C
                    : 1;
                var prefix = new SyntaxNode { Type = Kind.Prefix, Text = text[start..position], Breaks = breaks, Gap = gap };
                while (ReadNode(text, ref position) is { } inner)
                {
                    prefix.Children.Add(inner);
                    if (inner.Type is not (Kind.LineComment or Kind.BlockComment)) break;
                }

                return prefix;
            case ';':
                var end = text.IndexOf('\n', position);
                position = end < 0 ? text.Length : end;
                return new SyntaxNode
                    { Type = Kind.LineComment, Text = text[start..position].TrimEnd(), Breaks = breaks, Gap = gap };
            case '#' when position + 1 < text.Length && text[position + 1] == '|':
                var depth = 0;
                do
                {
                    if (text[position] == '#' && text[position + 1] == '|') { depth++; position += 2; }
                    else if (text[position] == '|' && text[position + 1] == '#') { depth--; position += 2; }
                    else position++;
                } while (depth > 0);

                return new SyntaxNode { Type = Kind.BlockComment, Text = text[start..position], Breaks = breaks, Gap = gap };
            case '"':
                for (position++; text[position] != '"'; position++)
                    if (text[position] == '\\') position++;
                position++;
                break;
            default:
                // A character literal may be of a delimiter, such as #\( , so step over that first.
                if (text[position] == '#' && position + 2 < text.Length && text[position + 1] == '\\') position += 3;
                while (position < text.Length && (!IsDelimiter(text[position]) || TypeNames.IsGenericComma(text, position)))
                    position++;
                break;
        }

        return new SyntaxNode { Type = Kind.Atom, Text = text[start..position], Breaks = breaks, Gap = gap };
    }

    private static bool IsDelimiter(char c) => char.IsWhiteSpace(c) || c is '(' or ')' or '"' or ';' or '\'' or '`' or ',';
}
