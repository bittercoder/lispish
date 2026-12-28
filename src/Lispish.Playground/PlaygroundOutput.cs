using System.Collections.Immutable;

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
    Clear,

    /// <summary>
    /// A value that is shown as something richer than text, such as a diagram. Its text is always the plain-text
    /// fallback, for a consumer that cannot render <see cref="PlaygroundOutput.MediaType"/>.
    /// </summary>
    Rich,

    /// <summary>A recording has had too much output, and keeps no more of it, except for errors.</summary>
    Truncated
}

/// <summary>A way to put an error right: what it does, and what was run with the change made in it.</summary>
public sealed record PlaygroundFix(string Title, string Source);

/// <summary>Something for the page to show.</summary>
public sealed record PlaygroundOutput(OutputKind Kind, string Text)
{
    /// <summary>For an error, the one line that is its exception's message.</summary>
    public string? Message { get; init; }

    /// <summary>For an error, the parts of its text that are coloured.</summary>
    public IReadOnlyList<HighlightSpan> Spans { get; init; } = [];

    /// <summary>For an error, the fixes that need nothing filled in.</summary>
    public IReadOnlyList<PlaygroundFix> Fixes { get; init; } = [];

    /// <summary>For rich output, what is best shown of the bundle, such as text/vnd.mermaid.</summary>
    public string? MediaType { get; init; }

    /// <summary>For rich output, every form of the value, by media type; text/plain is always there and is the text.</summary>
    public IReadOnlyDictionary<string, string> Bundle { get; init; } = ImmutableDictionary<string, string>.Empty; // shared, so that outputs without one are equal

    /// <summary>For rich output, an id which a later output with the same one replaces, as a live display is updated.</summary>
    public string? UpdateId { get; init; }
}
