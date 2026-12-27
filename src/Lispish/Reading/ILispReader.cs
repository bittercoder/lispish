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

    /// <summary>Whether what this reads goes on using the forms that bind names in lists, and define and lambda.</summary>
    bool KeepsOldForms => false;

    /// <summary>
    /// The form that starts at or after a point, which is moved past it, or null when there are no more. The file and
    /// entry are those of <see cref="SourcePosition"/>.
    /// </summary>
    /// <exception cref="ParseException">The text does not read.</exception>
    SExprBase? Read(string text, ref TextPoint at, int file, int entry);

    /// <summary>The form that is all of a text.</summary>
    /// <exception cref="ParseException">The text does not read, or does not hold exactly one form.</exception>
    SExprBase ReadOne(string text);

    /// <summary>Where the expression that starts at an index ends, or null if there is none to read there.</summary>
    int? EndOfExpression(string text, int start);

    /// <summary>Whether a character only separates what is around it, as whitespace does.</summary>
    bool IsBlank(char c);

    /// <summary>How an unquote is written.</summary>
    string Unquote => "~";

    /// <summary>How an unquote-splicing is written.</summary>
    string UnquoteSplicing => "~@";

    /// <summary>
    /// The marker before a list that starts at an offset, as #( or #C(: how long it is before the bracket, 0 where
    /// there is none, and whether the list is then a value rather than a call.
    /// </summary>
    (int Length, bool IsData) ListMarkerAt(string text, int offset) => default;

    /// <summary>
    /// How long the prefix of a form is that starts at an offset, where a token may start, as 1 for ' and 2 for ~@. It is
    /// 0 where none is written.
    /// </summary>
    int PrefixLength(string text, int offset) => Scanning.PrefixLength(text.AsSpan(offset), lispish: false);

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
