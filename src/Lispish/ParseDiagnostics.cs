using System.Globalization;

namespace Lispish;

/// <summary>
/// Says more about text that does not parse, by reading it again once the error is to be shown: where a missing
/// bracket or quote was probably meant to be, which token is at fault, and how to put it right. The parser does none
/// of this, so text that parses pays nothing for it.
/// </summary>
internal static class ParseDiagnostics
{
    public static Diagnostic Describe(ParseException e)
    {
        var at = new SourcePosition(e.Line, e.Column);
        var plain = new Diagnostic("Parse error") { Primary = new Label(at, e.Detail), Source = e.Code };
        if (e.Code is not { Text: var text } || OffsetOf(text, e.Line, e.Column) is not { } offset) return plain;

        return e.Detail switch
        {
            "Unterminated list, missing ')'" => UnterminatedList(plain, text, offset),
            "Unexpected ')'" => UnexpectedClose(plain, text, offset),
            "Unterminated string" => UnterminatedString(plain, text, offset),
            "Unterminated block comment" => plain with
            {
                Primary = new Label(at, e.Detail) { Length = 2 },
                Hint = text.IndexOf("#|", offset + 2, StringComparison.Ordinal) < 0
                    ? "Close it with |#."
                    : "Block comments nest, so each #| needs a |# of its own."
            },
            var detail => BadLiteral(plain, text, offset, detail)
        };
    }

    private static Diagnostic BadLiteral(Diagnostic plain, string text, int offset, string detail)
    {
        // A bad escape is reported from just after it.
        if (detail.StartsWith("Unknown escape", StringComparison.Ordinal)
            || detail.StartsWith("Invalid \\u escape", StringComparison.Ordinal))
        {
            if (offset < 2 || text[offset - 2] != '\\') return plain;
            var at = plain.Primary!.At;
            return plain with
            {
                Primary = new Label(new SourcePosition(at.Line, at.Column - 2), detail) { Length = 2 },
                Hint = detail[0] == 'U'
                    ? "The escapes are \\\\, \\\", \\n, \\r, \\t, \\uXXXX and \\u{...}. Write \\\\ for a backslash."
                    : null
            };
        }

        var length = detail.StartsWith("Expected an expression after", StringComparison.Ordinal)
            ? text.AsSpan(offset).StartsWith(",@") ? 2 : 1
            : TokenEnd(text, offset) - offset;
        return plain with
        {
            Primary = plain.Primary! with { Length = Math.Max(1, length) },
            Hint = HintFor(detail)
        };
    }

    private static string? HintFor(string detail)
    {
        if (detail.StartsWith("Division by zero", StringComparison.Ordinal))
            return "A ratio's second number cannot be 0.";
        if (detail.StartsWith("Radix ", StringComparison.Ordinal))
            return "Write the radix as a number from 2 to 36, as in 2r1010.";
        if (detail.StartsWith("Byte ", StringComparison.Ordinal))
            return "A byte is from 0 to 255. Leave off the b for an integer.";
        if (detail.StartsWith("Unknown symbolic value", StringComparison.Ordinal))
            return "The symbolic values are ##Inf, ##-Inf and ##NaN.";
        if (detail.StartsWith("Unknown character name", StringComparison.Ordinal))
            return "The named characters are #\\space, #\\newline, #\\tab, #\\return and #\\nul. "
                   + "#\\x41 gives one by its code.";

        const string marker = "for radix ";
        var found = detail.IndexOf(marker, StringComparison.Ordinal);
        if (found < 0) return null;
        var digits = detail.AsSpan(found + marker.Length);
        var radix = int.Parse(digits[..digits.IndexOf(' ')], CultureInfo.InvariantCulture);
        var letters = radix <= 10 ? "" : radix == 11 ? " and a" : $" and a-{(char)('a' + radix - 11)}";
        var numbers = radix == 2 ? "0 and 1" : $"0-{Math.Min(radix, 10) - 1}";
        return $"The digits of radix {radix} are {numbers}{letters}.";
    }

    private static Diagnostic UnterminatedList(Diagnostic plain, string text, int offset)
    {
        var open = new Stack<Token>();
        Token? last = null; // the latest token, which a missing bracket would follow
        foreach (var token in Tokens(text, offset))
        {
            // A list's items are indented further than its bracket, so a line that starts no further in was not
            // meant to be in it.
            if (token.FirstOnLine && token.Kind != ')' && last is { } before
                && open.TryPeek(out var list) && token.Indent <= list.Indent)
            {
                // The outermost of those that the line has left is the one that says most.
                var left = open.Last(l => token.Indent <= l.Indent);
                return plain with
                {
                    Primary = plain.Primary! with { Length = 1 },
                    Secondary = [Missing(before)],
                    Hint = $"Line {token.Line} is indented as if the list opened on line {left.Line} had been closed."
                };
            }

            if (token.Kind == '(') open.Push(token);
            else if (token.Kind == ')') open.TryPop(out _);
            last = token;
        }

        return plain with
        {
            Primary = plain.Primary! with { Length = 1 },
            Secondary = last is { } end ? [Missing(end)] : []
        };

        static Label Missing(Token before) =>
            new(new SourcePosition(before.EndLine, before.EndColumn), "a ) is probably missing here") { Length = 1 };
    }

    // The stray bracket is at the offset. What it closes too many of is before it.
    private static Diagnostic UnexpectedClose(Diagnostic plain, string text, int offset)
    {
        plain = plain with { Primary = plain.Primary! with { Length = 1 } };
        var open = new Stack<Token>();
        Token? closed = null; // the opening of the latest list to be complete at the top level
        Token? closer = null; // the latest closing bracket
        var after = false;
        foreach (var token in Tokens(text, 0))
        {
            if (token.Offset == offset)
            {
                after = true;
                continue;
            }

            // An indented line outside every list means that one was closed before it was meant to be.
            if (token.FirstOnLine && token.Kind != ')' && open.Count == 0 && closed is { } list
                && token.Indent > list.Indent)
            {
                var hint = $"Line {token.Line} is indented as if the list opened on line {list.Line} were still open.";
                return after || closer is not { } extra
                    ? plain with { Hint = hint }
                    : plain with
                    {
                        Secondary =
                        [
                            new Label(new SourcePosition(extra.Line, extra.Column), "this ) may be one too many")
                                { Length = 1 }
                        ],
                        Hint = hint
                    };
            }

            // Past the stray bracket, only the next line is of interest.
            if (after && token.FirstOnLine) break;
            if (after) continue;

            if (token.Kind == '(') open.Push(token);
            else if (token.Kind == ')')
            {
                closer = token;
                if (open.TryPop(out var opened) && open.Count == 0) closed = opened;
            }
        }

        return closed is { } complete
            ? plain with
            {
                Secondary =
                [
                    new Label(new SourcePosition(complete.Line, complete.Column), "this form is already complete")
                ]
            }
            : plain;
    }

    private static Diagnostic UnterminatedString(Diagnostic plain, string text, int offset)
    {
        plain = plain with { Primary = plain.Primary! with { Length = 1 } };
        if (text.EndsWith("\\\"", StringComparison.Ordinal) || text.AsSpan().TrimEnd().EndsWith("\\\")"))
            plain = plain with { Hint = "The \\\" near the end is a quote inside the string, so it does not end it." };

        // A missing quote pairs the later ones wrongly, leaving the last of them as the one never closed.
        foreach (var token in Tokens(text, 0))
        {
            if (token.Offset >= offset) break;
            if (token.Kind != '"' || token.EndLine == token.Line) continue;
            return plain with
            {
                Secondary =
                [
                    new Label(new SourcePosition(token.Line, token.Column),
                        "this string runs over lines; is its closing quote missing?") { Length = 1 }
                ]
            };
        }

        return plain;
    }

    // A bracket, string or other token. Indent is its column with tabs taken to the next multiple of four.
    private readonly record struct Token(
        char Kind, int Offset, int Line, int Column, int Indent, bool FirstOnLine, int EndLine, int EndColumn);

    // Reads as the parser does, but only so far as to tell brackets from what is in strings, characters and comments,
    // and never fails.
    private static IEnumerable<Token> Tokens(string text, int start)
    {
        var (line, column, indent) = (1, 1, 1);
        var i = 0;
        var lastLine = 0;

        void MoveTo(int end)
        {
            for (; i < end; i++)
            {
                if (text[i] == '\n') (line, column, indent) = (line + 1, 1, 1);
                else
                {
                    column++;
                    indent += text[i] == '\t' ? 4 - (indent - 1) % 4 : 1;
                }
            }
        }

        MoveTo(start);
        while (i < text.Length)
        {
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (char.IsWhiteSpace(c)) MoveTo(i + 1);
            else if (c == ';')
            {
                var newline = text.IndexOf('\n', i);
                MoveTo(newline < 0 ? text.Length : newline);
            }
            else if (c == '#' && next == '|') MoveTo(CommentEnd(text, i));
            else
            {
                var (at, atLine, atColumn, atIndent) = (i, line, column, indent);
                var kind = c is '(' or ')' or '"' ? c : 'a';
                MoveTo(c switch
                {
                    '(' or ')' or '\'' or '`' or ',' => i + 1,
                    '"' => StringEnd(text, i),
                    _ => TokenEnd(text, i)
                });
                var first = atLine != lastLine;
                lastLine = line;
                yield return new Token(kind, at, atLine, atColumn, atIndent, first, line, column);
            }
        }
    }

    private static int CommentEnd(string text, int start)
    {
        var (depth, i) = (1, start + 2);
        while (depth > 0 && i + 1 < text.Length)
        {
            if (text[i] == '|' && text[i + 1] == '#') { depth--; i += 2; }
            else if (text[i] == '#' && text[i + 1] == '|') { depth++; i += 2; }
            else i++;
        }

        return depth > 0 ? text.Length : i;
    }

    private static int StringEnd(string text, int start)
    {
        for (var i = start + 1; i < text.Length; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == '"') return i + 1;
        }

        return text.Length;
    }

    // Where an atom or character literal ends.
    private static int TokenEnd(string text, int start)
    {
        // The character after #\ is part of it, even if it is a bracket.
        var i = text.AsSpan(start).StartsWith("#\\") ? Math.Min(start + 3, text.Length) : start + 1;
        while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('(' or ')' or '"' or ';')) i++;
        return i;
    }

    private static int? OffsetOf(string text, int line, int column)
    {
        var start = 0;
        for (var number = 1; number < line; number++)
        {
            var newline = text.IndexOf('\n', start);
            if (newline < 0) return null;
            start = newline + 1;
        }

        var offset = start + column - 1;
        return offset < text.Length ? offset : null;
    }
}
