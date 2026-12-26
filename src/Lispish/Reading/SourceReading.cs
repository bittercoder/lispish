using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// Reads a whole file or REPL entry. A top-level require of a module that brings a reader changes the reader for what
/// follows it, which is decided from the text without loading the module.
/// </summary>
internal static class SourceReading
{
    // Texts that do not start in the Lispish reader, such as a later REPL entry. Kept for as long as the text is, so
    // that whatever reads it again, to show an error say, reads it the same way.
    private static readonly ConditionalWeakTable<string, ILispReader> Starts = [];

    public static ILispReader StartOf(string text) => Starts.TryGetValue(text, out var reader) ? reader : Readers.Lispish;

    /// <summary>The forms of a text, and the reader in force at its end.</summary>
    /// <param name="start">The reader to begin with, if not the one the text was last read with.</param>
    public static (IReadOnlyList<SExprBase> Forms, ILispReader End) ReadAll(
        string text, int file = 0, int entry = 0, ILispReader? start = null)
    {
        var reader = start ?? StartOf(text);
        if (reader != Readers.Lispish) Starts.AddOrUpdate(text, reader);

        var forms = new System.Collections.Generic.List<SExprBase>();
        var at = TextPoint.Start;
        while (Read(reader, text, ref at, file, entry) is { } form)
        {
            forms.Add(form);
            reader = BroughtBy(form) ?? reader;
        }

        return (forms, reader);
    }

    /// <summary>The reader in force at an offset in a text.</summary>
    public static ILispReader At(string text, int offset)
    {
        var reader = StartOf(text);
        if (!Readers.Modules.Any(m => text.Contains(m, StringComparison.Ordinal))) return reader;

        var at = TextPoint.Start;
        try
        {
            while (at.Offset <= offset && reader.Read(text, ref at, 0, 0) is { } form && at.Offset <= offset)
                reader = BroughtBy(form) ?? reader;
        }
        catch (ParseException)
        {
            // The reader that could not read on is the one in force from here.
        }

        return reader;
    }

    /// <summary>What the editing tools can do with all of a text, whichever readers it uses.</summary>
    public static ReaderCapabilities CapabilitiesOf(string text)
    {
        var reader = StartOf(text);
        var capabilities = reader.Capabilities;
        if (!Readers.Modules.Any(m => text.Contains(m, StringComparison.Ordinal))) return capabilities;

        var at = TextPoint.Start;
        try
        {
            while (reader.Read(text, ref at, 0, 0) is { } form)
                if (BroughtBy(form) is { } next)
                {
                    reader = next;
                    capabilities &= reader.Capabilities;
                }
        }
        catch (ParseException)
        {
            // As much as has been read says which readers there are.
        }

        return capabilities;
    }

    private static SExprBase? Read(ILispReader reader, string text, ref TextPoint at, int file, int entry)
    {
        try
        {
            return reader.Read(text, ref at, file, entry);
        }
        catch (ParseException e)
        {
            e.Reader = reader;
            throw;
        }
    }

    // (require a.module ...), with the module given by name.
    private static ILispReader? BroughtBy(SExprBase form) =>
        form is List { IsEmpty: false, First: Symbol { Package: null } head } list
        && Evaluator.Unprefixed(head.Name) == "require"
        && list.Rest is { IsEmpty: false, First: Symbol { Package: null } module }
            ? Readers.Of(module.Name)
            : null;
}
