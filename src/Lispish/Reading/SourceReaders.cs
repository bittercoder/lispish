using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>What the tools ask about a text's reader, place by place.</summary>
internal sealed class SourceReaders(string text)
{
    private static readonly ConditionalWeakTable<string, SourceReaders> OfTexts = [];

    public static SourceReaders Of(string text) => OfTexts.GetValue(text, t => new SourceReaders(t));

    public static SourceReaders Of(SourceText source) => Of(source.Text);

    public ILispReader At(int offset) => Readers.Lispish;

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

    /// <summary>What the editing tools can do with the text.</summary>
    public ReaderCapabilities Capabilities => Readers.Lispish.Capabilities;
}
