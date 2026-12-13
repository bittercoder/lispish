namespace Lispish.Playground;

public enum OutputKind
{
    /// <summary>Text the program wrote to the console, as it was written: it need not be whole lines.</summary>
    Printed,

    /// <summary>A value, or a page of one, as the terminal REPL prints it.</summary>
    Value,

    /// <summary>An error, as the terminal REPL shows it.</summary>
    Error,

    /// <summary>A request, with no text, to clear what has been shown.</summary>
    Clear
}

/// <summary>Something for the page to show.</summary>
public sealed record PlaygroundOutput(OutputKind Kind, string Text)
{
    /// <summary>For an error, the one line that is its exception's message.</summary>
    public string? Message { get; init; }

    /// <summary>For an error, the parts of its text that are coloured.</summary>
    public IReadOnlyList<HighlightSpan> Spans { get; init; } = [];
}
