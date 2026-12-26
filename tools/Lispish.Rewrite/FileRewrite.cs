namespace Lispish.Rewrite;

/// <summary>A file after rewriting. The notes' offsets are in the file as it was.</summary>
internal sealed record FileRewrite(string Text, IReadOnlyList<Edit> Edits, IReadOnlyList<Note> Notes)
{
    public static FileRewrite From(string text, IReadOnlyList<Edit> edits, IEnumerable<Note> notes) =>
        new(Rewrite.Edits.Apply(text, edits), edits, [.. notes.OrderBy(n => n.Offset)]);
}
