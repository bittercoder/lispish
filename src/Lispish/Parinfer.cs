namespace Lispish;

/// <summary>
/// Parinfer (https://shaunlebron.github.io/parinfer/), which keeps the brackets of Lisp code and its indentation in
/// step. In Indent Mode the indentation is what says where forms end, and the closing brackets are put there for you;
/// in Paren Mode the brackets say, and the indentation is made to agree; Smart Mode is Indent Mode that keeps the
/// structure of code that was written with brackets, and moves what is inside a line that is indented with it. The
/// work is done by <see cref="ParinferEngine"/>, a port of the library. This class is what the editors use: the text
/// and the cursor as offsets, and the text as it was before an edit where that matters. Where the text cannot be dealt
/// with (a string that is not ended, for example) it is given back as it was.
/// </summary>
public static class Parinfer
{
    /// <summary>An open bracket: what closes it, the column its form starts at, how far its body is indented, and the column inside it.</summary>
    public readonly record struct Bracket(char Close, int Col, int Indent);

    private enum Kind : byte { Code, String, Comment, Literal }

    private static bool IsSpace(char c) => c is ' ' or '\t';

    // What each character of the text is, and whether it ends inside a string or a block comment.
    private static (Kind[] Kinds, bool Unfinished) Classify(string text)
    {
        var kinds = new Kind[text.Length];
        var (n, i, unfinished) = (text.Length, 0, false);
        while (i < n)
        {
            var c = text[i];
            if (c == ';' || Scanning.StartsShebang(text, i))
            {
                while (i < n && text[i] != '\n') kinds[i++] = Kind.Comment;
            }
            else if (c == '"')
            {
                kinds[i++] = Kind.String;
                var ended = false;
                while (i < n && !ended)
                {
                    var d = text[i];
                    kinds[i++] = Kind.String;
                    if (d == '\\' && i < n) kinds[i++] = Kind.String;
                    else ended = d == '"';
                }

                unfinished |= !ended;
            }
            else if (c == '#' && i + 1 < n && text[i + 1] == '|')
            {
                var depth = 1;
                kinds[i] = kinds[i + 1] = Kind.Comment;
                i += 2;
                while (i < n && depth > 0)
                {
                    if (i + 1 < n && text[i] == '|' && text[i + 1] == '#')
                    {
                        depth--;
                        kinds[i] = kinds[i + 1] = Kind.Comment;
                        i += 2;
                    }
                    else if (i + 1 < n && text[i] == '#' && text[i + 1] == '|')
                    {
                        depth++;
                        kinds[i] = kinds[i + 1] = Kind.Comment;
                        i += 2;
                    }
                    else kinds[i++] = Kind.Comment;
                }

                unfinished |= depth > 0;
            }
            else if (c == '\\' && i + 1 < n && text[i + 1] != '\n')
            {
                kinds[i + 1] = Kind.Literal;
                i += 2;
            }
            else i++;
        }

        return (kinds, unfinished);
    }

    // Brackets that follow such a comment are inside it until it is ended, so nothing is inferred from them till then.
    internal static bool InBlockComment(string text) =>
        text.Contains("#|", StringComparison.Ordinal) && Syntax.OfPiece(text).Comments is [.., { IsBlock: true } last]
            && last.End == text.Length && !EndsBlockComment(text, last);

    private static bool EndsBlockComment(string text, Comment comment) =>
        Scanning.EndOfBlockComment(text + " ", comment.Start) <= text.Length;

    // Where an opening bracket's form starts (a # before it belongs to it), and how far in the lines of its body go.
    private static Bracket Opening(string text, Kind[] kinds, int i, int lineStart, int col)
    {
        var hash = i > lineStart && text[i - 1] == '#' && kinds[i - 1] == Kind.Code;
        var form = col - (hash ? 1 : 0);
        return new Bracket(BracketPairs.CloserOf(text[i]), form, text[i] == '[' || text[i] == '{' && !hash ? 1 : 2);
    }

    /// <summary>The brackets that are open at the cursor, outermost first.</summary>
    public static IReadOnlyList<Bracket> OpenAt(string text, int cursor)
    {
        text = text[..Math.Clamp(cursor, 0, text.Length)];
        var (kinds, _) = Classify(text);
        var stack = new List<Bracket>();
        var lineStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n') lineStart = i + 1;
            else if (kinds[i] != Kind.Code) continue;
            else if (BracketPairs.IsOpener(c)) stack.Add(Opening(text, kinds, i, lineStart, i - lineStart));
            else if (BracketPairs.IsCloser(c) && stack.Count > 0 && stack[^1].Close == c) stack.RemoveAt(stack.Count - 1);
        }

        return stack;
    }

    /// <summary>The indentation for a new line at the cursor: that of the body of the form that the cursor is in.</summary>
    public static string NextIndent(string text, int cursor) =>
        Classify(text[..Math.Clamp(cursor, 0, text.Length)]).Unfinished ? "" // a string is not indented
            : OpenAt(text, cursor) is [.., var form] ? new string(' ', form.Col + form.Indent) : "";


    /// <summary>What a mode gives: the text, the cursor, and whether it could be done. If it could not, the text is as it was.</summary>
    public readonly record struct Result(string Text, int Cursor, bool Success, string? Error = null);

    /// <summary>The modes of Parinfer: which of the brackets and the indentation says how the code is structured.</summary>
    public enum Mode { Indent, Paren, Smart }

    /// <summary>
    /// Applies a mode. Smart Mode needs the text as it was before the edit, and where the cursor was, to know what the edit
    /// was; the others ignore them.
    /// </summary>
    public static Result Apply(Mode mode, string? previous, string text, int cursor, int? previousCursor = null)
    {
        cursor = Math.Clamp(cursor, 0, text.Length);
        if (!SourceReading.CapabilitiesOf(text).HasFlag(ReaderCapabilities.Parinfer) || InBlockComment(text[..cursor]))
            return new Result(text, cursor, false);
        var (line, x) = Locate(text, cursor);
        var options = new ParinferOptions { CursorLine = line, CursorX = x };
        if (mode == Mode.Smart && previous is not null)
        {
            options = options with { Changes = ChangesBetween(previous, text) };
            if (previousCursor is { } before)
            {
                var (previousLine, previousX) = Locate(previous, Math.Clamp(before, 0, previous.Length));
                options = options with { PrevCursorLine = previousLine, PrevCursorX = previousX };
            }
        }

        var result = Run(mode, text, options);
        return result.Success
            ? new Result(result.Text, Offset(result.Text, result.CursorLine ?? line, result.CursorX ?? x), true)
            : new Result(text, cursor, false, result.Error?.Name);
    }

    /// <summary>A mode of the library itself, with its options, and everything that it gives.</summary>
    public static ParinferResult Run(Mode mode, string text, ParinferOptions options) => mode switch
    {
        Mode.Paren => ParinferEngine.ParenMode(text, options),
        Mode.Smart => ParinferEngine.SmartMode(text, options),
        _ => ParinferEngine.IndentMode(text, options),
    };

    /// <summary>Indent Mode: the text with the closing brackets that its indentation calls for, and the cursor moved with it.</summary>
    public static (string Text, int Cursor) IndentMode(string text, int cursor) =>
        Apply(Mode.Indent, null, text, cursor) is var (shown, at, _, _) ? (shown, at) : default;

    /// <summary>Paren Mode: the brackets as they are, and the lines moved in to agree with them. Forms that are not closed are an error.</summary>
    public static Result ParenMode(string text, int cursor) => Apply(Mode.Paren, null, text, cursor);

    /// <summary>Smart Mode: Indent Mode that takes into account what the edit was, from the text as it was before it.</summary>
    public static (string Text, int Cursor) SmartMode(string previous, string text, int cursor) =>
        Apply(Mode.Smart, previous, text, cursor) is var (shown, at, _, _) ? (shown, at) : default;

    // The line and the column that an offset in the text is at.
    private static (int Line, int X) Locate(string text, int offset)
    {
        var line = 0;
        var start = 0;
        for (var i = 0; i < offset; i++)
            if (text[i] == '\n') (line, start) = (line + 1, i + 1);
        return (line, offset - start);
    }

    // The offset that a line and a column are at.
    private static int Offset(string text, int line, int x)
    {
        var start = 0;
        for (var l = 0; l < line; l++)
        {
            var next = text.IndexOf('\n', start);
            if (next < 0) return text.Length;
            start = next + 1;
        }

        return Math.Min(start + x, text.Length);
    }

    // What was changed to make the text, as the one edit that it comes to: the part in the middle that differs.
    private static List<ParinferChange> ChangesBetween(string previous, string text)
    {
        var limit = Math.Min(previous.Length, text.Length);
        var prefix = 0;
        while (prefix < limit && previous[prefix] == text[prefix]) prefix++;
        var suffix = 0;
        while (suffix < limit - prefix && previous[^(1 + suffix)] == text[^(1 + suffix)]) suffix++;
        if (prefix == previous.Length && prefix == text.Length) return [];
        var (line, x) = Locate(text, prefix);
        return [new ParinferChange(line, x, previous[prefix..(previous.Length - suffix)], text[prefix..(text.Length - suffix)])];
    }
}
