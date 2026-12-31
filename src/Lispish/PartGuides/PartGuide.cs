namespace Lispish;

/// <summary>What signature help says of one part of a call.</summary>
/// <param name="Word">The part as the signature, or the shape around it, writes it, such as "[name value...]".</param>
/// <param name="Hint">A sentence that says how the part is written, shown where the cursor is at it.</param>
/// <param name="Shapes">How it is written inside its brackets: a line for each, shown where the cursor is in one.</param>
internal sealed record PartGuide(string Word, string Hint, params CallShape[] Shapes);

/// <summary>How a part is written inside its brackets.</summary>
/// <param name="Written">
/// The brackets and what is in them, such as "[name value ...]", "(case field...)" or "('catch pattern name body...)". A
/// word of "..." alone says that the words before it are written over and over. A first word that starts with ' or : is
/// written as it is, and picks this shape wherever the list is.
/// </param>
/// <param name="Hint">Said in the line, where the word at the cursor has no hint of its own; else the part's hint.</param>
/// <param name="Parts">The words in it that have something of their own to say.</param>
internal sealed record CallShape(string Written, string? Hint = null, params PartGuide[] Parts)
{
    /// <summary>A vector of parameters, shown as the one of defn is.</summary>
    public static readonly CallShape ParameterList = new("[parameter...]");

    public char Open => Written[0];

    public char Close => Written[^1];

    public string? Head => Written[1] is '\'' or ':' ? Written[1..^1].Split(' ')[0].TrimStart('\'') : null;

    public IReadOnlyList<string> Words { get; } =
        FormHelp.Parse($"(_ {(Written[1] == '\'' ? Written[2..^1] : Written[1..^1])})").Parameters;
}
