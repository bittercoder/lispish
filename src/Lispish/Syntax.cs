using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary><see cref="Vector"/> is written with [ ], and <see cref="Braces"/> is a map or a set.</summary>
internal enum NodeKind { Atom, String, List, Vector, Braces }

/// <summary>A list, atom or other form of a document, by where it is written. One not yet closed runs to the end of the text.</summary>
internal sealed class Node(NodeKind kind, int start, Node? parent)
{
    public NodeKind Kind { get; } = kind;
    public int Start { get; } = start;
    public int End { get; set; }
    public bool Closed { get; set; } = true;
    public Node? Parent { get; } = parent;
    public List<Node> Children { get; } = [];

    public string TextIn(string source) => source[Start..End];

    /// <summary>A list or a vector, either of which may bind names.</summary>
    public bool IsSequence => Kind is NodeKind.List or NodeKind.Vector;

    public bool IsContainer => Kind is NodeKind.List or NodeKind.Vector or NodeKind.Braces;

    /// <summary>The atom that a list written with ( ) starts with, which is usually what it calls, else null.</summary>
    public Node? Head => Kind == NodeKind.List && Children is [{ Kind: NodeKind.Atom } head, ..] ? head : null;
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

    /// <summary>
    /// The shape of a text. Where a top-level form is never closed, a form that defines something and starts a line is taken
    /// to be at the top level itself, so that what is after an unfinished definition is not inside it.
    /// </summary>
    public static Syntax Of(string text) => Shapes.GetValue(text, OfPiece);

    // Every check and every part of editing help asks of the same text, so its shape is kept for as long as the text
    // is. No one changes a shape once it has been read.
    private static readonly ConditionalWeakTable<string, Syntax> Shapes = [];

    /// <summary>
    /// The same of a piece cut from a document to be asked about once, which there is one of for each definition and
    /// is not worth keeping.
    /// </summary>
    public static Syntax OfPiece(string text)
    {
        var syntax = Read(text, recover: false);
        return syntax.Top is [.., { Closed: false }] ? Read(text, recover: true) : syntax;
    }

    // What a top-level form starts with, beside the heads of DefinitionHeads, and that is seldom written at the start of a
    // line inside another form.
    private static readonly HashSet<string> TopLevelHeads = new(StringComparer.Ordinal)
    {
        "defmacro", "defpattern", "defgeneric", "defmethod", "defrecord", "defunion", "defclass", "definterface",
        "defprotocol", "defexception", "defonce", "defserver", "defstage", "defendpoints", "require", "module",
        "deprecate", "import"
    };

    private static bool StartsDefinition(string text, int at)
    {
        if (at >= text.Length || text[at] != '(') return false;
        var end = at + 1;
        while (end < text.Length && !Highlighter.EndsName(text, end)) end++;
        var head = text[(at + 1)..end];
        return DefinitionHeads.IsDefinition(head) || TopLevelHeads.Contains(head);
    }

    private static Syntax Read(string text, bool recover)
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
            if (recover && open is not null && (i == 0 || text[i - 1] == '\n') && StartsDefinition(text, i))
            {
                for (; open is not null; open = open.Parent) open.End = i;
            }

            if (readers.At(i).IsBlank(c))
            {
                i++;
            }
            // A marker is no form of its own.
            else if (c == '#' && readers.At(i).ListMarkerAt(text, i) is var (marker, _) && marker > 0)
            {
                i += marker;
            }
            else if (readers.At(i).PrefixLength(text, i) is var written and > 0)
            {
                i++;
                // The @ of ~@ stays on the name after it, which is how a splice is told from another unquote.
                if (written == 2)
                {
                    var name = i;
                    while (i < text.Length && !Highlighter.EndsName(text, i)) i++;
                    Add(new Node(NodeKind.Atom, name, open) { End = i });
                }
            }
            else if (c == ';')
            {
                while (i < text.Length && text[i] != '\n') i++;
                syntax.Comments.Add(new Comment(start, i, false));
            }
            else if (c == '#' && i + 1 < text.Length && text[i + 1] == '|')
            {
                i = Scanning.EndOfBlockComment(text, i);
                syntax.Comments.Add(new Comment(start, i, true));
            }
            else if (BracketPairs.IsOpener(c) || c == '#' && i + 1 < text.Length && text[i + 1] == '{')
            {
                // A set starts at its #, so that it is one form.
                if (c == '#') i++;
                var node = new Node(BracketPairs.KindOf(text[i]), start, open) { Closed = false, End = text.Length };
                Add(node);
                open = node;
                i++;
            }
            else if (BracketPairs.IsCloser(c))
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
                var ended = i < text.Length;
                // A string that is never ended stops where the next definition starts.
                i = ended ? i + 1 : recover && NextDefinition(text, start) is { } next ? next : text.Length;
                Add(new Node(NodeKind.String, start, open) { End = i, Closed = ended });
            }
            else if (Scanning.CharacterPrefix(text.AsSpan(i)) is var prefix and > 0)
            {
                // A character, which may be of a bracket or a quote, and so is no more a name than a string is.
                i = Math.Min(i + prefix + 1, text.Length);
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

    private static int? NextDefinition(string text, int from)
    {
        for (var at = text.IndexOf("\n(", from, StringComparison.Ordinal); at >= 0; at = text.IndexOf("\n(", at + 1, StringComparison.Ordinal))
            if (StartsDefinition(text, at + 1))
                return at + 1;
        return null;
    }

    /// <summary>The innermost list, vector, map or set that has the offset between its brackets, or null at the top level.</summary>
    public Node? Around(int offset)
    {
        Node? found = null;
        var level = Top;
        while (level.FirstOrDefault(n => n.IsContainer && n.Start < offset && (offset < n.End || !n.Closed && offset <= n.End)) is { } list)
        {
            found = list;
            level = list.Children;
        }

        return found;
    }
}
