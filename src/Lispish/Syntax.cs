namespace Lispish;

internal enum NodeKind { Atom, String, List }

/// <summary>A list, atom or string of a document, by where it is written. A list not yet closed runs to the end of the text.</summary>
internal sealed class Node(NodeKind kind, int start, Node? parent)
{
    public NodeKind Kind { get; } = kind;
    public int Start { get; } = start;
    public int End { get; set; }
    public bool Closed { get; set; } = true;
    public Node? Parent { get; } = parent;
    public List<Node> Children { get; } = [];
}

/// <summary>A comment, as a line comment (<c>;</c>) or a block comment.</summary>
internal sealed record Comment(int Start, int End, bool IsBlock);

/// <summary>
/// The shape of a document as far as brackets, strings and comments go. Unlike the parser it copes with text that is
/// still being typed, which is when editing assistance is most wanted.
/// </summary>
internal sealed class Syntax
{
    public List<Node> Top { get; } = [];
    public List<Comment> Comments { get; } = [];

    public static Syntax Of(string text)
    {
        var syntax = new Syntax();
        Node? open = null;
        var readers = SourceReaders.Of(text);
        var i = 0;
        void Add(Node node) => (open?.Children ?? syntax.Top).Add(node);
        while (i < text.Length)
        {
            var c = text[i];
            var start = i;
            if (char.IsWhiteSpace(c) || c is '\'' or '`' or ','
                // The @ of ,@ and ~@ stays on the name after it, which is how a splice is told from another unquote.
                || (c == '~' || c == '@' && (i == 0 || text[i - 1] is not (',' or '~')))
                && readers.At(i) == Readers.Lispish)
            {
                i++;
            }
            else if (c == ';')
            {
                while (i < text.Length && text[i] != '\n') i++;
                syntax.Comments.Add(new Comment(start, i, false));
            }
            else if (c == '#' && i + 1 < text.Length && text[i + 1] == '|')
            {
                var depth = 0;
                while (i < text.Length)
                {
                    if (text[i] == '#' && i + 1 < text.Length && text[i + 1] == '|') (depth, i) = (depth + 1, i + 2);
                    else if (text[i] == '|' && i + 1 < text.Length && text[i + 1] == '#')
                    {
                        (depth, i) = (depth - 1, i + 2);
                        if (depth == 0) break;
                    }
                    else i++;
                }

                i = Math.Min(i, text.Length);
                syntax.Comments.Add(new Comment(start, i, true));
            }
            else if (c is '(' or '[')
            {
                var node = new Node(NodeKind.List, i, open) { Closed = false, End = text.Length };
                Add(node);
                open = node;
                i++;
            }
            else if (c is ')' or ']')
            {
                if (open is not null)
                {
                    open.End = i + 1;
                    open.Closed = true;
                    open = open.Parent;
                }

                i++;
            }
            else if (c == '"')
            {
                for (i++; i < text.Length && text[i] != '"'; i++)
                    if (text[i] == '\\') i++;
                i = Math.Min(i + 1, text.Length);
                Add(new Node(NodeKind.String, start, open) { End = i });
            }
            else if (c == '\\' || c == '#' && i + 1 < text.Length && text[i + 1] == '\\')
            {
                // A character, which may be of a bracket or a quote, and so is no more a name than a string is.
                i = Math.Min(i + (c == '#' ? 3 : 2), text.Length);
                while (i < text.Length && !Highlighter.EndsName(text, i)) i++;
                Add(new Node(NodeKind.String, start, open) { End = i });
            }
            else
            {
                while (i < text.Length && !Highlighter.EndsName(text, i)) i++;
                if (i == start) i++;
                Add(new Node(NodeKind.Atom, start, open) { End = i });
            }
        }

        return syntax;
    }

    /// <summary>The innermost list that has the offset between its brackets, or null at the top level.</summary>
    public Node? ListAround(int offset)
    {
        Node? found = null;
        var level = Top;
        while (level.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start < offset && (offset < n.End || !n.Closed && offset <= n.End)) is { } list)
        {
            found = list;
            level = list.Children;
        }

        return found;
    }

    /// <summary>Whether the offset is inside a comment or a string.</summary>
    public bool InsideCommentOrString(int offset) =>
        Comments.Any(c => c.Start < offset && (offset < c.End || offset == c.End && !c.IsBlock)) || StringAround(Top, offset);

    private static bool StringAround(List<Node> nodes, int offset)
    {
        foreach (var node in nodes)
        {
            if (node.Kind == NodeKind.String && node.Start < offset && offset < node.End) return true;
            if (node.Kind == NodeKind.List && node.Start < offset && offset <= node.End && StringAround(node.Children, offset)) return true;
        }

        return false;
    }
}
