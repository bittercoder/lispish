namespace Lispish;

/// <summary>A piece of source text, and what it is called: a file's path, or null for what was typed or given.</summary>
public sealed record SourceText(string? Name, string Text)
{
    // What the language has worked out about how to read the text.
    internal Attachment Reading;

    // Takes no part in whether two sources are equal.
    internal struct Attachment : IEquatable<Attachment>
    {
        public object? Value;

        public readonly bool Equals(Attachment other) => true;

        public override readonly int GetHashCode() => 0;
    }
}
