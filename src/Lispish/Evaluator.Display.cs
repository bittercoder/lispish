namespace Lispish;

/// <summary>A value that is shown as something richer than text: each form it has, and an id if it replaces an earlier display.</summary>
/// <param name="Bundle">The text of the value by media type, text/plain first.</param>
public sealed record Display(IReadOnlyList<KeyValuePair<string, string>> Bundle, string? UpdateId)
{
    /// <summary>The text that stands for the value where nothing richer can be shown.</summary>
    public string PlainText => Bundle[0].Value;
}

public sealed partial class Evaluator
{
    /// <summary>
    /// What a value shows as if it satisfies the Displayable protocol (see display.lsp), or null if it does not. It is an
    /// error if its bundle has no text/plain or holds anything but strings.
    /// </summary>
    public Display? DisplayOf(SExprBase value)
    {
        var quoted = new List([new Symbol("quote"), value]);
        var parts = Eval(new List([new Symbol("%display-parts"), quoted]));
        if (parts is not List { Count: 2 } pair) return null;

        var bundle = ((List)pair[1]).Select(entry => KeyValuePair.Create(
            ((StringValue)((List)entry)[0]).Value, ((StringValue)((List)entry)[1]).Value)).ToList();
        return new Display(bundle, (pair[0] as StringValue)?.Value);
    }
}
