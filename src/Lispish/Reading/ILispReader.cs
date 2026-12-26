namespace Lispish;

/// <summary>Which of the editing tools can work on what a reader reads. Tools leave other text alone.</summary>
[Flags]
internal enum ReaderCapabilities
{
    None = 0,
    BracketCompletion = 1,
    Parinfer = 2,
    Formatting = 4,
    Highlighting = 8,

    /// <summary>A fix may write s-expressions into the text.</summary>
    SourceFixes = 16,
    All = BracketCompletion | Parinfer | Formatting | Highlighting | SourceFixes
}

/// <summary>A place in a text that reading has got to.</summary>
internal readonly record struct TextPoint(int Offset, int Line, int Column)
{
    public static TextPoint Start => new(0, 1, 1);
}

/// <summary>
/// Turns text into forms that have their positions in it. Nothing that uses one may depend on what the text looks like.
/// An instance is shared by all threads.
/// </summary>
internal interface ILispReader
{
    ReaderCapabilities Capabilities { get; }

    /// <summary>
    /// The form that starts at or after a point, which is moved past it, or null when there are no more. The file and
    /// entry are those of <see cref="SourcePosition"/>.
    /// </summary>
    /// <exception cref="ParseException">The text does not read.</exception>
    SExprBase? Read(string text, ref TextPoint at, int file, int entry);

    /// <summary>The form that is all of a text.</summary>
    /// <exception cref="ParseException">The text does not read, or does not hold exactly one form.</exception>
    SExprBase ReadOne(string text)
    {
        var at = TextPoint.Start;
        var form = Read(text, ref at, 0, 0) ?? throw new ParseException("Expected an expression but found end of input", 1, 1);
        return Read(text, ref at, 0, 0) is null ? form : throw new ParseException("Unexpected input after expression", at.Line, at.Column);
    }

    /// <summary>Where the expression that starts at an index ends, or null if there is none to read there.</summary>
    int? EndOfExpression(string text, int start);

    /// <summary>Whether a character at the start of a token is a prefix of the form that follows it.</summary>
    bool IsPrefix(char c) => c is '\'' or '`' or ',';

    /// <summary>
    /// The prefix or bracket that the form at an offset was written with, where that may be one of several ways to
    /// write it, such as [ or ~. Otherwise null.
    /// </summary>
    string? Spelling(string text, int offset) => null;

    /// <summary>Whether the text stopped part way through a form, so that more of it may be to come.</summary>
    bool IsIncomplete(ParseException error) => error.Kind == ParseErrorKind.Incomplete;

    /// <summary>What to show for text that did not read.</summary>
    Diagnostic Describe(ParseException error) => new("Parse error")
    {
        Primary = new Label(new SourcePosition(error.Line, error.Column), error.Detail), Source = error.Code
    };
}
