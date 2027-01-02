namespace Lispish;

/// <summary>A place in the source that a diagnostic points at, and what to say under it.</summary>
public sealed record Label
{
    public Label(SourcePosition At) : this(At, null)
    {
    }

    public Label(SourcePosition At, string? Text) => (this.At, this.Text) = (At, Text);

    public SourcePosition At { get; init; }

    public string? Text { get; init; }


    /// <summary>How many characters to mark, or 0 to mark the expression that is read there.</summary>
    public int Length { get; init; }
}

/// <summary>
/// What an error has to say, in parts, for <c>DiagnosticRenderer</c> to lay out. The exception's Message stays
/// the one line that code sees.
/// </summary>
public sealed record Diagnostic
{
    public Diagnostic(string Title) => this.Title = Title;

    public string Title { get; init; }

    // What an editor's problem card opens with, where the exception's message would not say it as plainly.
    internal string? Headline { get; init; }

    // The card's advice, where it can say more than the terminal's does.
    internal string? CardHint { get; init; }


    /// <summary>Whether it is something that may be wrong, as <c>lispish check</c> reports, rather than an error.</summary>
    public bool IsWarning { get; init; }

    /// <summary>Where the error is. Its position is the error's if it has none of its own.</summary>
    public Label? Primary { get; init; }

    /// <summary>Other places that help to explain it.</summary>
    public IReadOnlyList<Label> Secondary { get; init; } = [];

    /// <summary>A paragraph of explanation, shown below the source.</summary>
    public string? Text { get; init; }

    public string? Expected { get; init; }
    public string ExpectedIntro { get; init; } = "Expected:";
    public string? Actual { get; init; }
    public string ActualIntro { get; init; } = "But found:";
    public string? Hint { get; init; }

    /// <summary>
    /// Ways to put it right, as edits to the source, the likeliest first. Where there is a <see cref="Hint"/> it
    /// introduces them, and otherwise each is introduced by its title.
    /// </summary>
    public IReadOnlyList<Fix> Fixes { get; init; } = [];

    /// <summary>The calls that were waiting when the error was raised, innermost first. Tail calls are not among them.</summary>
    public IReadOnlyList<CalledFrom> Calls { get; init; } = [];

    /// <summary>The text that places with no file or entry of their own are in, as for a parse error.</summary>
    public SourceText? Source { get; init; }
}
