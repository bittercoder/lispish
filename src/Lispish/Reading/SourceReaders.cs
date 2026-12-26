using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>Which reader is in force where in a text. It is worked out when first asked for, and kept.</summary>
internal sealed class SourceReaders(string text, ILispReader start)
{
    // For callers that have only the text, which therefore starts in the Lispish reader.
    private static readonly ConditionalWeakTable<string, SourceReaders> OfTexts = [];

    private (int Offset, ILispReader Reader)[]? _switches;

    public ILispReader Start => start;

    public static SourceReaders Of(string text) => OfTexts.GetValue(text, t => new SourceReaders(t, Readers.Lispish));

    /// <summary>For text that starts in a reader, which is the Lispish one unless it is said.</summary>
    public static SourceReaders Of(string text, ILispReader? start) =>
        start is null || start == Readers.Lispish ? Of(text) : new SourceReaders(text, start);

    public static SourceReaders Of(SourceText source)
    {
        if (source.Reading.Value is SourceReaders kept && ReferenceEquals(kept.Text, source.Text)) return kept;

        // A copy of a source with other text starts in the reader that the original did.
        var made = new SourceReaders(source.Text, (source.Reading.Value as SourceReaders)?.Start ?? Readers.Lispish);
        source.Reading.Value = made;
        return made;
    }

    /// <summary>Has a source begin in a reader other than the Lispish one, as a later REPL entry may.</summary>
    public static void Begin(SourceText source, ILispReader reader)
    {
        if (reader != Readers.Lispish) source.Reading.Value = new SourceReaders(source.Text, reader);
    }

    private string Text => text;

    public ILispReader At(int offset)
    {
        var reader = start;
        foreach (var (from, next) in Switches)
        {
            if (from > offset) break;
            reader = next;
        }

        return reader;
    }

    /// <summary>
    /// Where the name starts of the token that a cursor is in or just after, past any prefixes before <paramref name="end"/>,
    /// which is the cursor unless it is said.
    /// </summary>
    public int NameStart(int cursor, int? end = null)
    {
        var start = cursor;
        while (start > 0 && !Highlighter.EndsName(text, start - 1)) start--;
        var limit = end ?? cursor;
        while (start < limit && At(start).PrefixLength(text, start) is var length and > 0) start = Math.Min(start + length, limit);
        return start;
    }

    /// <summary>The prefix that ends at an offset, or nothing.</summary>
    public ReadOnlySpan<char> PrefixBefore(int offset)
    {
        for (var length = 2; length > 0; length--)
            if (offset >= length && At(offset - length).PrefixLength(text, offset - length) == length)
                return text.AsSpan(offset - length, length);
        return default;
    }

    /// <summary>What the editing tools can do with all of the text, whichever readers it uses.</summary>
    public ReaderCapabilities Capabilities
    {
        get
        {
            var capabilities = start.Capabilities;
            if (Readers.AllHave(capabilities)) return capabilities;
            foreach (var (_, reader) in Switches) capabilities &= reader.Capabilities;
            return capabilities;
        }
    }

    private (int Offset, ILispReader Reader)[] Switches => _switches ??= Find();

    private (int, ILispReader)[] Find()
    {
        if (!Readers.Modules.Any(m => text.Contains(m, StringComparison.Ordinal))) return [];

        var found = new System.Collections.Generic.List<(int, ILispReader)>();
        var reader = start;
        try
        {
            var walk = new FormWalk(text, 0, 0, start);
            while (walk.Next() is not null)
                if (walk.Reader != reader)
                    found.Add((walk.End, reader = walk.Reader));
        }
        catch (ParseException)
        {
            // The reader that could not read on is the one in force from there.
        }

        return [.. found];
    }
}
