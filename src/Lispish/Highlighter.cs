using System.Text;

namespace Lispish;

/// <summary>How a character of source is shown.</summary>
public enum Style { Plain, Head, Text, Comment, Unmatched, Bracket1, Bracket2, Bracket3, Name, Constant, Number, Keyword, Type }

/// <summary>
/// Colours source text for a terminal. It does not use the parser, as it has to cope with text that is still being
/// typed: unclosed lists, strings and comments, and stray closing brackets.
/// </summary>
public static class Highlighter
{
    private const string Reset = "\u001b[0m";

    /// <summary>
    /// The style of each character. A bracket and the one that closes it share a colour, which depends on how deeply
    /// they are nested. The name at the front of a list, usually of a function, stands out from its arguments.
    /// </summary>
    /// <param name="text">The source.</param>
    /// <param name="names">
    /// Whether to tell apart the names that are not at the front of a list, such as variables, which are otherwise plain.
    /// </param>
    public static Style[] Classify(string text, bool names = false) => Classify(text, names, Evaluator.CoreForms);

    /// <summary>The same, for code that may use forms that a host has added.</summary>
    internal static Style[] Classify(string text, bool names, FormRegistry forms)
    {
        FormsInText? seen = null;
        var styles = new Style[text.Length];
        if (!SourceReading.CapabilitiesOf(text).HasFlag(ReaderCapabilities.Highlighting)) return styles;
        var readers = SourceReaders.Of(text);
        var depth = 0;
        var atHead = false; // whether the next atom is the first item of a list
        var namesNext = false; // whether a list coming next holds names being bound, rather than being a call
        var untilNames = 0; // how many atoms are still to come before a form's list of names
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            var start = i;
            if (readers.At(i).IsBlank(c))
            {
                i++;
            }
            else if (c == ';' || Scanning.StartsShebang(text, i))
            {
                while (i < text.Length && text[i] != '\n') i++;
                Array.Fill(styles, Style.Comment, start, i - start);
            }
            else if (c == '#' && Next(text, i) == '|')
            {
                i = Scanning.EndOfBlockComment(text, i);
                Array.Fill(styles, Style.Comment, start, i - start);
            }
            else if (c == '(')
            {
                var (marker, literal) = MarkerBefore(text, i, readers);
                styles[i] = Bracket(depth++);
                untilNames = 0;
                var before = i - marker - 1;
                atHead = !namesNext && !literal && (before < 0 || text[before] is not ('\'' or '`')); // quoted data is not a call
                namesNext = false;
                i++;
            }
            else if (c == ')')
            {
                styles[i] = depth == 0 ? Style.Unmatched : Bracket(--depth);
                atHead = namesNext = false;
                untilNames = 0;
                i++;
            }
            else if (c is '[' or ']' or '{' or '}')
            {
                if (c is '[' or '{') styles[i] = Bracket(depth++);
                else styles[i] = depth == 0 ? Style.Unmatched : Bracket(--depth);
                atHead = namesNext = false;
                untilNames = 0;
                i++;
            }
            else if (c == '"')
            {
                for (i++; i < text.Length && text[i] != '"'; i++)
                    if (text[i] == '\\') i++;
                i = Math.Min(i + 1, text.Length);
                Array.Fill(styles, Style.Text, start, i - start);
                atHead = namesNext = false;
            }
            else if (readers.At(i).PrefixLength(text, i) is var written and > 0)
            {
                atHead = namesNext = false;
                i += written;
            }
            else
            {
                var prefix = Scanning.CharacterPrefix(text.AsSpan(i));
                var character = prefix > 0;
                // The character itself may be a bracket or quote.
                if (character) i = Math.Min(i + prefix + 1, text.Length);
                while (i < text.Length && !EndsName(text, i)) i++;
                // A comma is a delimiter that is not whitespace everywhere, so is stepped over where nothing else was.
                if (i == start) i++;
                if (character) Array.Fill(styles, Style.Text, start, i - start);
                else if (text.AsSpan(start, i - start) is "nil" or "true" or "false")
                    Array.Fill(styles, Style.Constant, start, i - start);
                else if (atHead && !char.IsAsciiDigit(c) && c != ':') Array.Fill(styles, Style.Head, start, i - start);
                else if (IsNumber(text.AsSpan(start, i - start))) Array.Fill(styles, Style.Number, start, i - start);
                else if (c == ':' && i - start > 1) Array.Fill(styles, Style.Keyword, start, i - start);
                else if (names && IsName(text.AsSpan(start, i - start))) Array.Fill(styles, Style.Name, start, i - start);
                var at = 0;
                if (atHead && !character)
                {
                    // A macro that declares its shape says where its names are, as a form does.
                    seen ??= FormsInText.Of(text, forms);
                    at = seen.Find(text.AsSpan(start, i - start))?.Described?.NamesAt ?? 0;
                }
                if (at > 0) (untilNames, namesNext) = (at - 1, at == 1);
                else (untilNames, namesNext) = (Math.Max(untilNames - 1, 0), untilNames == 1);
                atHead = false;
            }
        }

        if (text.Contains(":type", StringComparison.Ordinal))
            foreach (var name in TypePlace.Names(text, Syntax.Of(text).Top))
                Array.Fill(styles, Style.Type, name.Start, Math.Min(name.End, text.Length) - name.Start);

        return styles;
    }

    private static bool IsNumber(ReadOnlySpan<char> atom) =>
        atom.Length > 2 && atom[0] == '#' && atom[1] is 'b' or 'B' or 'o' or 'O' or 'x' or 'X' ||
        atom.Length > 0 && (char.IsAsciiDigit(atom[0]) || atom.Length > 1 && atom[0] is '-' or '+' && char.IsAsciiDigit(atom[1]));

    // Not a number, a keyword, a constant or the "&" before the rest of the parameters.
    private static bool IsName(ReadOnlySpan<char> atom) =>
        atom.Length > 0 && atom[0] is not (':' or '#' or '&') && !char.IsAsciiDigit(atom[0])
        && !(atom.Length > 1 && atom[0] is '-' or '+' && char.IsAsciiDigit(atom[1]))
        && atom is not ("nil" or "true" or "false");

    /// <summary>The text with colour codes, starting at <paramref name="from"/> but coloured as part of the whole.</summary>
    public static string Render(string text, int from = 0) => Render(text, from, Evaluator.CoreForms);

    internal static string Render(string text, int from, FormRegistry forms) =>
        Render(text, from, Classify(text, names: false, forms));

    /// <summary>The same, with the styles of the text already worked out, for one that renders it in pieces.</summary>
    internal static string Render(string text, int from, Style[] styles)
    {
        var result = new StringBuilder();
        var current = Style.Plain;
        for (var i = from; i < text.Length; i++)
        {
            if (styles[i] != current)
            {
                // An unmatched bracket sets the background too, which only a reset undoes.
                if (current == Style.Unmatched && styles[i] != Style.Plain) result.Append(Reset);
                current = styles[i];
                result.Append(Code(current));
            }

            result.Append(text[i]);
        }

        if (current != Style.Plain) result.Append(Reset);
        return result.ToString();
    }

    private static string Code(Style style) => style switch
    {
        Style.Head => "\u001b[94m",          // blue
        Style.Text => "\u001b[38;5;209m",    // peach
        Style.Comment => "\u001b[32m",       // green
        Style.Unmatched => "\u001b[97;41m",  // white on red
        Style.Bracket1 => "\u001b[33m",      // yellow
        Style.Bracket2 => "\u001b[35m",      // magenta
        Style.Bracket3 => "\u001b[36m",      // cyan
        Style.Constant => "\u001b[95m",      // bright magenta, so nil and true stand out from printed text
        Style.Number => "\u001b[38;5;179m",  // gold
        Style.Keyword => "\u001b[38;5;80m",  // aqua
        Style.Type => "\u001b[38;5;115m",    // sea green
        _ => Reset                           // the terminal's own colour
    };

    private static Style Bracket(int depth) => Style.Bracket1 + depth % 3;

    private static char Next(string text, int i) => i + 1 < text.Length ? text[i + 1] : '\0';

    /// <summary>
    /// Whether the character cannot be part of a name. As in the parser, the commas of "&lt;,&gt;", which say how many
    /// parameters a generic .NET type has, are part of one.
    /// </summary>
    internal static bool EndsName(string text, int i) =>
        IsDelimiter(text[i]) && !TypeNames.IsGenericComma(text, i) && !IsInArraySuffix(text, i);

    private static bool IsDelimiter(char c) =>
        char.IsWhiteSpace(c) || Scanning.Delimiters.Contains(c);

    // The [ , or ] of a [] or [,] that follows a name, as in System.Byte[].
    private static bool IsInArraySuffix(string text, int i)
    {
        var open = i;
        if (text[open] == ']') open--;
        while (open >= 0 && text[open] == ',') open--;
        return open > 0 && text[open] == '[' && (!IsDelimiter(text[open - 1]) || text[open - 1] == ']')
            && Parser.ArraySuffix(text.AsSpan(open)) > i - open;
    }

    // The marker, such as the # of #(, of the list whose bracket is at an offset.
    internal static (int Length, bool IsData) MarkerBefore(string text, int bracket, SourceReaders readers)
    {
        for (var length = 1; length <= 2; length++)
            if (bracket >= length && readers.At(bracket).ListMarkerAt(text, bracket - length) is var marker
                && marker.Length == length)
                return marker;
        return default;
    }
}
