namespace Lispish;

/// <summary>
/// Which argument of a built-in was at fault, and what it should have been. A built-in knows no more than this: whatever
/// made the call turns it into a diagnostic, underlining the expression that was written for the argument.
/// </summary>
internal sealed record Blame(int Argument, string Function, string Expected, SExprBase Actual)
{
    /// <summary>Whether the function expects this of all its arguments, not only the one at fault.</summary>
    public bool Every { get; init; }

    /// <summary>What <see cref="Function"/> names: a function, or a special form.</summary>
    public string Sort { get; init; } = "function";

    public string? Hint { get; init; }

    /// <summary>Finds the part at fault in what was written for the argument, where only part of it is.</summary>
    public Func<SExprBase, SourcePosition>? Within { get; init; }

    /// <summary>Whether to say what was given under the call, where the argument itself cannot be underlined.</summary>
    public bool LabelsCall { get; init; }

    /// <summary>
    /// For two arguments that only clash with each other, so that neither is expected: the other one, and what is said
    /// of the two.
    /// </summary>
    public (int Argument, SExprBase Value, string Title)? Other { get; init; }

    /// <summary>For an argument that is wrong for another reason than its type: the title, and what to say under it.</summary>
    public (string Title, string Note)? Fault { get; init; }

    /// <summary>With <see cref="Fault"/>, what was expected of what and what was given in its place.</summary>
    public (string Intro, string Expected, string Given)? Wanted { get; init; }
}
