using System.Buffers;

namespace Lispish;

/// <summary>The parts of s-expression text that the parser and the tools that only scan it must agree on.</summary>
internal static class Scanning
{
    /// <summary>What ends a name, as whitespace also does.</summary>
    public static readonly SearchValues<char> Delimiters = SearchValues.Create("()[]{}\";'`,");

    /// <summary>
    /// The length of the prefix that the text starts with, such as ' or ~@, or 0. In Lispish a comma is whitespace, and
    /// otherwise it unquotes, as , and ,@ do in Common Lisp.
    /// </summary>
    public static int PrefixLength(ReadOnlySpan<char> text, bool lispish) => text switch
    {
        ['\'' or '`', ..] => 1,
        [',', '@', ..] when !lispish => 2,
        [',', ..] when !lispish => 1,
        ['~', '@', ..] when lispish => 2,
        ['~' or '@', ..] when lispish => 1,
        _ => 0
    };

    /// <summary>The length of the \ or #\ that the text starts with, which begins a character, or 0.</summary>
    public static int CharacterPrefix(ReadOnlySpan<char> text) => text switch
    {
        ['\\', ..] => 1,
        ['#', '\\', ..] => 2,
        _ => 0
    };

    /// <summary>
    /// Where a name that starts at an index, and has got to another, ends: at whitespace or one of the delimiters. The
    /// [] of an array type and the commas of a generic type's &lt;,&gt; are part of it.
    /// </summary>
    public static int EndOfName(ReadOnlySpan<char> text, int start, int from, SearchValues<char> delimiters)
    {
        var end = from;
        while (end < text.Length)
        {
            var c = text[end];
            if (!char.IsWhiteSpace(c) && !delimiters.Contains(c)) end++;
            else if (end > start && Parser.ArraySuffix(text[end..]) is var suffix and > 0) end += suffix;
            else if (TypeNames.IsGenericComma(text, end)) end++;
            else break;
        }

        return end;
    }

    /// <summary>
    /// Where the #| comment that starts at an index ends. Block comments nest, and one not closed runs to the end.
    /// </summary>
    public static int EndOfBlockComment(ReadOnlySpan<char> text, int start)
    {
        var (depth, i) = (0, start);
        while (i < text.Length)
        {
            if (text[i..] is ['#', '|', ..]) (depth, i) = (depth + 1, i + 2);
            else if (text[i..] is ['|', '#', ..])
            {
                (depth, i) = (depth - 1, i + 2);
                if (depth == 0) return i;
            }
            else i++;
        }

        return text.Length;
    }
}
