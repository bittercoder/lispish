namespace Lispish;

/// <summary>Reads a whole file or REPL entry.</summary>
internal static class SourceReading
{
    public static IReadOnlyList<SExprBase> ReadAll(string text, int file = 0, int entry = 0)
    {
        var at = TextPoint.Start;
        var forms = new System.Collections.Generic.List<SExprBase>();
        while (Readers.Lispish.Read(text, ref at, file, entry) is { } form) forms.Add(form);
        return forms;
    }

    /// <summary>The forms from one offset of a source to another.</summary>
    public static IReadOnlyList<SExprBase> ReadSlice(SourceText source, int start, int end) =>
        ReadAll(source.Text[start..end]);

    /// <summary>The reader in force at an offset in a text.</summary>
    public static ILispReader At(string text, int offset) => SourceReaders.Of(text).At(offset);

    /// <summary>The reader in force at an offset in a source.</summary>
    public static ILispReader At(SourceText source, int offset) => SourceReaders.Of(source).At(offset);

    /// <summary>The reader for code at a position, whether or not its source is to be had.</summary>
    public static ILispReader ReaderOf(SourcePosition at) =>
        SourceStore.TextFrom(at) is var (source, offset) ? At(source, offset) : Readers.Lispish;

    /// <summary>Whether a fix may write s-expressions at an offset in a source.</summary>
    public static bool TakesFixes(SourceText source, int offset) =>
        At(source, offset).Capabilities.HasFlag(ReaderCapabilities.SourceFixes);

    /// <summary>How the form at a position was written, as <see cref="ILispReader.Spelling"/> says it.</summary>
    public static string? SpellingAt(SourcePosition at) =>
        SourceStore.TextFrom(at) is var (source, offset) ? At(source, offset).Spelling(source.Text, offset) : null;

    /// <summary>What the editing tools can do with all of a text.</summary>
    public static ReaderCapabilities CapabilitiesOf(string text) => SourceReaders.Of(text).Capabilities;
}
