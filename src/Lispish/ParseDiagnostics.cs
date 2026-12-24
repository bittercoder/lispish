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
            "The code is nested too deeply" => plain with
            {
                Title = e.Detail,
                Primary = new Label(at, "there are too many brackets open here") { Length = 1 },
                Hint = "Give the inner parts names with let or define, so that less is nested in one expression."
            },
            "Unterminated string" => UnterminatedString(plain, text, offset),
            "Unterminated block comment" => plain with
            {
                Primary = new Label(at, e.Detail) { Length = 2 },
                Hint = text.IndexOf("#|", offset + 2, StringComparison.Ordinal) < 0
                    ? "Close it with |#."
                    : "Block comments nest, so each #| needs a |# of its own.",
                Fixes = FirstThatReads(text, ClosingComment(text))
            },
            var detail => BadLiteral(plain, text, offset, detail)
        };
    }

    // A way of putting a bracket or quote right, which is offered if the text then reads.
    private readonly record struct Repair(
        string Title, Confidence Confidence, params (int At, int Length, string Text)[] Edits);

    private static IReadOnlyList<Fix> FirstThatReads(string text, IEnumerable<Repair> repairs)
    {
        foreach (var repair in repairs)
        {
            var fix = new Fix(repair.Title,
                [.. repair.Edits.Select(e => new Edit(PositionOf(text, e.At), e.Length, e.Text))], repair.Confidence);
            try
            {
                Parser.ParseAll(Fix.Apply(text, fix.Edits));
                return [fix];
            }
            catch (ParseException)
            {
                // Not this one.
            }
        }

        return [];
    }

    private static SourcePosition PositionOf(string text, int offset)
    {
        var before = text.AsSpan(0, offset);
        return new SourcePosition(before.Count('\n') + 1, offset - before.LastIndexOf('\n'));
    }

    private static IEnumerable<Repair> ClosingComment(string text)
    {
        var end = text.AsSpan().TrimEnd().Length;
        for (var n = 1; n <= 3; n++)
            yield return new Repair("Close the block comment with |#", Confidence.Likely,
                (end, 0, string.Concat(Enumerable.Repeat(" |#", n))));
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
                    Hint = $"Line {token.Line} is indented as if the list opened on line {left.Line} had been closed.",
                    Fixes = FirstThatReads(text, ClosingList(text, before, token.Indent))
                };
            }

            if (token.Kind == '(') open.Push(token);
            else if (token.Kind == ')') open.TryPop(out _);
            last = token;
        }

        return plain with
        {
            Primary = plain.Primary! with { Length = 1 },
            Secondary = last is { } end ? [Missing(end)] : [],
            Fixes = last is { } final ? FirstThatReads(text, ClosingList(text, final, null)) : []
        };

        static Label Missing(Token before) =>
            new(new SourcePosition(before.EndLine, before.EndColumn), "a ) is probably missing here") { Length = 1 };
    }

    // The ways a list that was never closed may be put right: by closing those that the indentation says were left,
    // by a ] or } that was meant for a ), or by closing what is open at the end.
    private static IEnumerable<Repair> ClosingList(string text, Token before, int? indent)
    {
        // The parser stops at the innermost list left open, and there may be others around it.
        var open = new Stack<Token>();
        var (left, end) = (0, 0);
        var after = before.Offset + before.Length;
        foreach (var token in Tokens(text, 0))
        {
            if (token.Kind == '(') open.Push(token);
            else if (token.Kind == ')') open.TryPop(out _);
            end = token.Offset + token.Length;
            if (token.Offset == before.Offset) left = indent is { } line ? open.Count(l => line <= l.Indent) : 0;
        }

        var depth = open.Count;
        if (left > 0)
        {
            var closing = new string(')', left);
            yield return new Repair($"Add the missing {closing}", Confidence.Likely, (after, 0, closing));
            // More than one bracket may be missing, further on.
            if (depth > left)
                yield return new Repair($"Add the missing {closing}", Confidence.Suggestion,
                    (after, 0, closing), (end, 0, new string(')', depth - left)));
        }

        for (var i = end - 1; i >= 0; i--)
            if (text[i] is ']' or '}')
                yield return new Repair($"Replace {text[i]} with )", Confidence.Likely, (i, 1, ")"));

        // Where more than one list is open, any of them may have been meant to close sooner.
        if (depth > 0)
            yield return new Repair($"Add the missing {new string(')', depth)}",
                depth == 1 && left == 0 ? Confidence.Likely : Confidence.Suggestion, (end, 0, new string(')', depth)));
    }

    // The stray bracket is at the offset. What it closes too many of is before it.
    private static Diagnostic UnexpectedClose(Diagnostic plain, string text, int offset)
    {
        plain = plain with { Primary = plain.Primary! with { Length = 1 } };
        var open = new Stack<Token>();
        Token? closed = null; // the opening of the latest list to be complete at the top level
        Token? closer = null; // the latest closing bracket
        var after = false;

        // Taking out a bracket, or making it the one that a map or a set was waiting for.
        IReadOnlyList<Fix> Removing(int at, Confidence confidence) => FirstThatReads(text,
        [
            new Repair("Remove the extra )", confidence, (at, 1, "")),
            new Repair("Replace ) with }", Confidence.Likely, (offset, 1, "}"))
        ]);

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
                    // The one to remove may not be the one the parser stopped at.
                    ? plain with { Hint = hint, Fixes = Removing(offset, Confidence.Suggestion) }
                    : plain with
                    {
                        Secondary =
                        [
                            new Label(new SourcePosition(extra.Line, extra.Column), "this ) may be one too many")
                                { Length = 1 }
                        ],
                        Hint = hint,
                        Fixes = Removing(extra.Offset, Confidence.Likely)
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

        plain = plain with { Fixes = Removing(offset, Confidence.Likely) };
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

        // After a \" near the end, a backslash may have been what was meant, so nothing is proposed.
        if (plain.Hint is null) plain = plain with { Fixes = FirstThatReads(text, ClosingString(text, offset)) };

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

    // A string may run over lines, so the quote is taken to be missing at the end of the line that opens it, before
    // as few of the brackets that are there as will let the text read.
    private static IEnumerable<Repair> ClosingString(string text, int offset)
    {
        var end = text.IndexOf('\n', offset) is var newline and >= 0 ? newline : text.Length;
        while (end > offset + 1 && char.IsWhiteSpace(text[end - 1])) end--;
        for (var at = end; at > offset; at--)
        {
            yield return new Repair("Close the string with \"", Confidence.Likely, (at, 0, "\""));
            if (text[at - 1] != ')') yield break;
        }
    }

    // A bracket, string or other token. Indent is its column with tabs taken to the next multiple of four.
    private readonly record struct Token(
        char Kind, int Offset, int Line, int Column, int Indent, bool FirstOnLine, int EndLine, int EndColumn,
        int Length);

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
                yield return new Token(kind, at, atLine, atColumn, atIndent, first, line, column, i - at);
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
