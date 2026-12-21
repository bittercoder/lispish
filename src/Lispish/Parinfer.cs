using System.Text;

namespace Lispish;

/// <summary>
/// Indent Mode, as Parinfer does it (https://shaunlebron.github.io/parinfer/): the indentation of the code says where
/// its forms end, so the brackets that close them are put there for you. The web editor has the same in JavaScript
/// (parinfer.js), and both are tested against the cases in tests/parinfer-cases.json, so change them together.
/// </summary>
/// <remarks>
/// A line that is indented no further than the bracket of a form is outside that form, so that form is closed at the
/// end of the last line of code before it. Closing brackets at the end of a line are worked out again, except those
/// before the cursor, which are what has just been typed. A closing bracket that matches nothing is dropped. Strings,
/// comments, #| |# and #\( are not code, and text that ends inside a string or a block comment is left as it is.
/// </remarks>
public static class Parinfer
{
    /// <summary>An open bracket: what closes it, the column its form starts at, and how far its body is indented.</summary>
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
            if (c == ';')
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
            else if (c == '#' && i + 2 < n && text[i + 1] == '\\')
            {
                kinds[i + 2] = Kind.Literal;
                i += 3;
            }
            else i++;
        }

        return (kinds, unfinished);
    }

    private static char CloserOf(char opener) => opener == '(' ? ')' : '}';

    // Where an opening bracket's form starts (a # before it belongs to it), and how far in the lines of its body go.
    private static Bracket Opening(string text, Kind[] kinds, int i, int lineStart, int col)
    {
        var hash = i > lineStart && text[i - 1] == '#' && kinds[i - 1] == Kind.Code;
        return new Bracket(CloserOf(text[i]), col - (hash ? 1 : 0), text[i] == '{' && !hash ? 1 : 2);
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
            else if (c is '(' or '{') stack.Add(Opening(text, kinds, i, lineStart, i - lineStart));
            else if (c is ')' or '}' && stack.Count > 0 && stack[^1].Close == c) stack.RemoveAt(stack.Count - 1);
        }

        return stack;
    }

    /// <summary>The indentation for a new line at the cursor: that of the body of the form that the cursor is in.</summary>
    public static string NextIndent(string text, int cursor) =>
        Classify(text[..Math.Clamp(cursor, 0, text.Length)]).Unfinished ? "" // a string is not indented
            : OpenAt(text, cursor) is [.., var form] ? new string(' ', form.Col + form.Indent) : "";

    private sealed class Line
    {
        public string? Raw;
        public StringBuilder Head = new();
        public StringBuilder Closers = new();
        public string Tail = "";
        public int CursorHead = -1, CursorTail = -1, CursorRaw = -1;
    }

    /// <summary>
    /// The text with the closing brackets that its indentation calls for, and the cursor moved with what is changed around
    /// it. The cursor stays before brackets that are put where it is, so that what is typed there goes inside them.
    /// </summary>
    public static (string Text, int Cursor) IndentMode(string text, int cursor)
    {
        var (kinds, unfinished) = Classify(text);
        // Brackets put at the end of the code would go inside what is not ended, and be taken for part of it.
        if (unfinished) return (text, cursor);

        var rows = text.Split('\n');
        var stack = new List<Bracket>();
        var lines = new List<Line>();
        Line? lastCode = null;
        var cursorLine = -1;

        bool Significant(int i) => kinds[i] != Kind.Comment && !(kinds[i] == Kind.Code && (IsSpace(text[i]) || text[i] == '\r'));

        var start = 0;
        for (var li = 0; li < rows.Length; li++)
        {
            var row = rows[li];
            var end = start + row.Length;
            var cursorCol = cursor >= start && cursor <= end && cursorLine < 0 ? cursor - start : -1;
            var last = start - 1;
            for (var i = end - 1; i >= start; i--)
                if (Significant(i)) { last = i; break; }

            // Spaces between the code and the cursor are kept, so that a space can be typed before the brackets.
            var stop = last + 1;
            if (cursorCol >= 0 && start + cursorCol > stop && text[stop..(start + cursorCol)].All(IsSpace)) stop = start + cursorCol;

            if (last < start && stop == start)
            {
                var raw = new Line { Raw = row };
                if (cursorCol >= 0) (cursorLine, raw.CursorRaw) = (li, cursorCol);
                lines.Add(raw);
                start = end + 1;
                continue;
            }

            // The brackets at the end of the code are the ones that are worked out again.
            var trail = last + 1;
            while (trail > start && kinds[trail - 1] == Kind.Code && (text[trail - 1] is ')' or '}' || IsSpace(text[trail - 1]))) trail--;
            var line = new Line { Tail = text[stop..end] };
            var free = new List<bool>(); // whether each character of the head is code, as spaces in a string are not to be trimmed
            var where = new List<int>();
            var indented = start > 0 && kinds[start - 1] != Kind.Code;
            for (var i = start; i < stop; i++)
            {
                where.Add(line.Head.Length);
                var c = text[i];
                if (kinds[i] == Kind.Code && c is ')' or '}')
                {
                    var typed = i >= trail && cursorCol >= 0 && i < cursor;
                    if ((i < trail || typed) && stack.Count > 0 && stack[^1].Close == c)
                    {
                        stack.RemoveAt(stack.Count - 1);
                        line.Head.Append(c);
                        free.Add(true);
                    }

                    continue;
                }

                if (!indented && Significant(i))
                {
                    indented = true;
                    var col = line.Head.Length; // as it comes out, after any brackets before it are dropped
                    while (stack.Count > 0 && stack[^1].Col >= col)
                    {
                        lastCode!.Closers.Append(stack[^1].Close);
                        stack.RemoveAt(stack.Count - 1);
                    }
                }

                if (kinds[i] == Kind.Code && c is '(' or '{') stack.Add(Opening(text, kinds, i, start, line.Head.Length));
                line.Head.Append(c);
                free.Add(kinds[i] == Kind.Code);
            }

            where.Add(line.Head.Length);
            var keep = cursorCol >= 0 ? where[Math.Min(cursorCol, where.Count - 1)] : 0;
            while (line.Head.Length > keep && free[^1] && IsSpace(line.Head[^1]))
            {
                line.Head.Length--;
                free.RemoveAt(free.Count - 1);
            }

            if (cursorCol >= 0)
            {
                cursorLine = li;
                if (cursorCol <= stop - start) line.CursorHead = Math.Min(where[cursorCol], line.Head.Length);
                else line.CursorTail = cursorCol - (stop - start);
            }

            lines.Add(line);
            if (line.Head.Length > 0) lastCode = line;
            start = end + 1;
        }

        while (stack.Count > 0)
        {
            lastCode!.Closers.Append(stack[^1].Close);
            stack.RemoveAt(stack.Count - 1);
        }

        var (offset, at) = (0, cursor);
        var result = new StringBuilder();
        for (var li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            var shown = line.Raw ?? line.Head.ToString() + line.Closers + line.Tail;
            if (cursorLine == li)
                at = offset + (line.Raw is not null ? line.CursorRaw
                    : line.CursorHead >= 0 ? line.CursorHead
                    : line.Head.Length + line.Closers.Length + line.CursorTail);
            offset += shown.Length + 1;
            if (li > 0) result.Append('\n');
            result.Append(shown);
        }

        return (result.ToString(), at);
    }
}
