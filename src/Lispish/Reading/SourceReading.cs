namespace Lispish;

/// <summary>
/// Reads a whole file or REPL entry. A top-level require of a module that brings a reader changes the reader for what
/// follows it, which is decided from the text without loading the module.
/// </summary>
internal static class SourceReading
{
    public static ILispReader StartOf(SourceText source) => SourceReaders.Of(source).Start;

    /// <summary>The forms of a text, and the reader in force at its end.</summary>
    public static (IReadOnlyList<SExprBase> Forms, ILispReader End) ReadAll(
        string text, int file = 0, int entry = 0, ILispReader? start = null)
    {
        var walk = new FormWalk(text, file, entry, start ?? Readers.Lispish);
        var forms = new System.Collections.Generic.List<SExprBase>();
        while (walk.Next() is { } form) forms.Add(form);
        return (forms, walk.Reader);
    }

    /// <summary>The forms from one offset of a source to another.</summary>
    public static IReadOnlyList<SExprBase> ReadSlice(SourceText source, int start, int end) =>
        ReadAll(source.Text[start..end], start: At(source, start)).Forms;

    /// <summary>The reader in force at an offset in a text.</summary>
    public static ILispReader At(string text, int offset) => SourceReaders.Of(text).At(offset);

    /// <summary>The reader in force at an offset in a source.</summary>
    public static ILispReader At(SourceText source, int offset) => SourceReaders.Of(source).At(offset);

    /// <summary>The reader for code at a position, whether or not its source is to be had.</summary>
    public static ILispReader ReaderOf(SourcePosition at) =>
        SourceStore.TextFrom(at) is var (source, offset) ? At(source, offset)
        : at.KeepsOldForms ? Readers.CommonLisp
        : Readers.Lispish;

    /// <summary>Whether a fix may write s-expressions at an offset in a source.</summary>
    public static bool TakesFixes(SourceText source, int offset) =>
        At(source, offset).Capabilities.HasFlag(ReaderCapabilities.SourceFixes);

    /// <summary>How the form at a position was written, as <see cref="ILispReader.Spelling"/> says it.</summary>
    public static string? SpellingAt(SourcePosition at) =>
        SourceStore.TextFrom(at) is var (source, offset) ? At(source, offset).Spelling(source.Text, offset) : null;

    /// <summary>What the editing tools can do with all of a text, whichever readers it uses.</summary>
    public static ReaderCapabilities CapabilitiesOf(string text) => SourceReaders.Of(text).Capabilities;

    // (require a.module ...), with the module given by name.
    internal static ILispReader? BroughtBy(SExprBase form) =>
        form is List { IsEmpty: false, First: Symbol { Package: null } head } list
        && Evaluator.Unprefixed(head.Name) == "require"
        && list.Rest is { IsEmpty: false, First: Symbol { Package: null } module }
            ? Readers.Of(module.Name)
            : null;
}

/// <summary>Reads the forms of a text one at a time, changing reader where one of them brings another.</summary>
internal struct FormWalk(string text, int file, int entry, ILispReader reader)
{
    private TextPoint _at = TextPoint.Start;

    /// <summary>The reader for what follows the latest form.</summary>
    public ILispReader Reader { get; private set; } = reader;

    /// <summary>Where the latest form ends.</summary>
    public readonly int End => _at.Offset;

    /// <summary>The next form, or null when there are no more.</summary>
    /// <exception cref="ParseException">The text does not read.</exception>
    public SExprBase? Next()
    {
        try
        {
            var form = Reader.Read(text, ref _at, file, entry);
            if (form is not null) Reader = SourceReading.BroughtBy(form) ?? Reader;
            return form;
        }
        catch (ParseException e)
        {
            e.Reader = Reader;
            throw;
        }
    }
}
