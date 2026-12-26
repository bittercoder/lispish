using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>How sure a <see cref="Fix"/> is to be what was meant.</summary>
public enum Confidence
{
    /// <summary>Only one thing could have been meant.</summary>
    Certain,

    /// <summary>One good guess, such as the only name that is near.</summary>
    Likely,

    /// <summary>One of several, or one that changes what the program means or leaves a part to fill in.</summary>
    Suggestion
}

/// <summary>A change to source text: <paramref name="Length"/> characters at a place become <paramref name="Text"/>.</summary>
/// <param name="At">Where it starts. Its file, or entry, is the text to change.</param>
/// <param name="Length">How many characters it replaces, which is 0 to insert.</param>
public sealed record Edit(SourcePosition At, int Length, string Text);

/// <summary>A way to put an error right, as edits to make to the source. Nothing makes them without being asked.</summary>
/// <param name="Title">What it does, to be read on its own, as in an editor's list of quick fixes.</param>
public sealed partial record Fix(string Title, IReadOnlyList<Edit> Edits, Confidence Confidence)
{
    /// <summary>
    /// A fix that puts code in place of the expression that is at a position. Null if the source is not to be had. Code
    /// with a part to fill in, written as &lt;value&gt;, is only ever a suggestion.
    /// </summary>
    public static Fix? Replace(SourcePosition at, string code) => Replace(at, code, null, Confidence.Likely);

    /// <summary>The same, with a title of its own.</summary>
    public static Fix? Replace(SourcePosition at, string code, string? title) =>
        Replace(at, code, title, Confidence.Likely);

    /// <summary>The same, saying too how sure the fix is.</summary>
    public static Fix? Replace(SourcePosition at, string code, string? title, Confidence confidence)
    {
        if (Hooks.ExpressionAt(at) is not { } written) return null;

        return new Fix(title ?? $"Replace {written} with {code}", [new Edit(at, written.Length, code)],
            HasPlaceholder(code) ? Confidence.Suggestion : confidence);
    }

    /// <summary>Whether code has a part such as &lt;value&gt; that the reader has to fill in.</summary>
    internal static bool HasPlaceholder(string code) => Placeholder().IsMatch(code);

    /// <summary>The text with edits made in it. They must be of this text, and not overlap.</summary>
    public static string Apply(string text, IEnumerable<Edit> edits)
    {
        foreach (var edit in edits.OrderByDescending(e => OffsetOf(text, e.At)).ThenByDescending(e => e.Length))
        {
            var at = OffsetOf(text, edit.At)!.Value;
            text = string.Concat(text.AsSpan(0, at), edit.Text, text.AsSpan(at + edit.Length));
        }

        return text;
    }

    internal static int? OffsetOf(string text, SourcePosition at)
    {
        var start = 0;
        for (var line = 1; line < at.Line; line++)
        {
            var newline = text.IndexOf('\n', start);
            if (newline < 0) return null;
            start = newline + 1;
        }

        var offset = start + at.Column - 1;
        return at.IsKnown && offset <= text.Length ? offset : null;
    }

    // <value>, but not a generic type such as List<System.Int32>, whose < follows a name.
    [GeneratedRegex(@"(?<=^|[\s(])<[a-z][a-z-]*>(?=$|[\s)])")]
    private static partial Regex Placeholder();
}

/// <summary>
/// An exception that knows how its cause can be put right. One thrown by a host function, or raised with
/// raise-error :exception, has its fixes shown with the error.
/// </summary>
public interface IOffersFixes
{
    /// <param name="at">Where the call that failed is written.</param>
    IEnumerable<Fix> FixesFor(SourcePosition at);
}
