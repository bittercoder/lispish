namespace Lispish;

/// <summary>A piece of source text, and what it is called: a file's path, or null for what was typed or given.</summary>
public sealed record SourceText(string? Name, string Text);
