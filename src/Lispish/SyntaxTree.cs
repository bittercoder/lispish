using System.Buffers;

namespace Lispish;

/// <summary>
/// Code as it was written, for <see cref="Formatter"/>. Unlike <see cref="Parser"/>, it keeps comments, line breaks
/// and the spelling of every token. It expects text that <see cref="Parser"/> accepts.
/// </summary>
internal sealed class SyntaxNode
{
    public enum Kind { Atom, List, Prefix, LineComment, BlockComment }

    public required Kind Type { get; init; }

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

    public string Closer => Text switch { "(" => ")", "[" => "]", _ => "}" };

    private static readonly SearchValues<char> Delimiters = SearchValues.Create("()[]{}\";'`,");

    public static List<SyntaxNode> Read(string text, SourceReaders readers)
    {
        var position = 0;
        var nodes = new List<SyntaxNode>();
        while (ReadNode(text, readers, ref position) is { } node) nodes.Add(node);
        return nodes;
    }

    // The next node, or null at a closing bracket (which is consumed) or the end.
    private static SyntaxNode? ReadNode(string text, SourceReaders readers, ref int position)
    {
        var (start, breaks) = (position, 0);
        for (; position < text.Length && char.IsWhiteSpace(text[position]); position++)
            if (text[position] == '\n') breaks++;
        var gap = breaks > 0 ? "" : text[start..position];
        if (position >= text.Length) return null;

        start = position;
        var opener = text.AsSpan(position) switch
        {
            ['(' or '[' or '{', ..] => 1,
            ['#', '{', ..] => 2,
            _ => 0
        };
        if (opener > 0)
        {
            position += opener;
            var list = new SyntaxNode { Type = Kind.List, Text = text[start..position], Breaks = breaks, Gap = gap };
            while (ReadNode(text, readers, ref position) is { } item) list.Children.Add(item);
            return list;
        }

        if (text[position] is ')' or ']' or '}')
        {
            position++;
            return null;
        }

        if (PrefixLength(text.AsSpan(position), readers.At(position)) is var length and > 0)
        {
            position += length;
            var prefix = new SyntaxNode { Type = Kind.Prefix, Text = text[start..position], Breaks = breaks, Gap = gap };
            while (ReadNode(text, readers, ref position) is { } inner)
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
                var end = text.IndexOf('\n', position);
                position = end < 0 ? text.Length : end;
                return new SyntaxNode
                    { Type = Kind.LineComment, Text = text[start..position].TrimEnd(), Breaks = breaks, Gap = gap };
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
                position = Scanning.EndOfName(text, start, position, Delimiters);
                break;
        }

        return new SyntaxNode { Type = type, Text = text[start..position], Breaks = breaks, Gap = gap };
    }

    // #'f reads as f, #(1 2) is a vector and #C(1 2) a complex number.
    private static int PrefixLength(ReadOnlySpan<char> text, ILispReader reader) => text switch
    {
        ['#', '\'', ..] => 2,
        ['#', '(', ..] => 1,
        ['#', 'C' or 'c', '(', ..] => 2,
        [',', '@', ..] => 2,
        ['~', '@', ..] when reader.IsPrefix('~') => 2,
        [var c, ..] when reader.IsPrefix(c) => 1,
        _ => 0
    };
}
