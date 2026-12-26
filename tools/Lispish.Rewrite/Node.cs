namespace Lispish.Rewrite;

internal enum NodeKind { List, Vector, Map, Set, Complex, Prefix, Atom, String, Character }

internal sealed record Node(NodeKind Kind, int Start, int End, string Text, IReadOnlyList<Node> Children)
{
    /// <summary>False for a list that the text ends inside.</summary>
    public bool Closed { get; init; } = true;

    public string? Prefix => Kind == NodeKind.Prefix ? Text : null;

    public Node? Head => Kind == NodeKind.List && Children.Count > 0 ? Children[0] : null;

    public string? Word => Kind == NodeKind.Atom ? Text : null;
}

internal readonly record struct Span(int Start, int End);
