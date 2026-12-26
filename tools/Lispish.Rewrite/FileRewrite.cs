namespace Lispish.Rewrite;

internal sealed record FileRewrite(string Text, IReadOnlyList<Edit> Edits, IReadOnlyList<Note> Notes)
{
    public static FileRewrite From(string text, IReadOnlyList<Edit> edits, IEnumerable<Note> notes) =>
        new(Rewrite.Edits.Apply(text, edits), edits, [.. notes.OrderBy(n => n.Offset)]);
}
