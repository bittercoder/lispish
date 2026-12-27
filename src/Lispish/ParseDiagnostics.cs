using System.Buffers;
using System.Globalization;

namespace Lispish;

/// <summary>
/// Says more about text that does not parse, by reading it again once the error is to be shown: where a missing
/// bracket or quote was probably meant to be, which token is at fault, and how to put it right. The parser does none
/// of this, so text that parses pays nothing for it.
/// </summary>
internal static class ParseDiagnostics
{
    private static readonly SearchValues<char> AfterToken = SearchValues.Create("()[]{}\";,");

    public static Diagnostic Describe(ParseException e)
    {
        var at = new SourcePosition(e.Line, e.Column);
        var plain = new Diagnostic("Parse error") { Primary = new Label(at, e.Detail), Source = e.Code };
        if (e.Code is not { Text: var text } source || OffsetOf(text, e.Line, e.Column) is not { } offset) return plain;

        return e.Detail switch
        {
            "Unterminated list, missing ')'" or "Unterminated vector, missing ']'"
                or "Unterminated map, missing '}'" or "Unterminated set, missing '}'" => Unterminated(plain, source, offset),
            "Unexpected ')'" or "Unexpected ']'" or "Unexpected '}'" => UnexpectedClose(plain, source, offset),
            "The code is nested too deeply" => plain with
            {
                Title = e.Detail,
                Primary = new Label(at, "there are too many brackets open here") { Length = 1 },
                Hint = "Give the inner parts names with let or define, so that less is nested in one expression."
            },
            "Unterminated string" => UnterminatedString(plain, source, offset),
            "Unterminated block comment" => plain with
            {
                Primary = new Label(at, e.Detail) { Length = 2 },
                Hint = text.IndexOf("#|", offset + 2, StringComparison.Ordinal) < 0
                    ? "Close it with |#."
                    : "Block comments nest, so each #| needs a |# of its own.",
                Fixes = FirstThatReads(source, ClosingComment(text))
            },
            "#() cannot be written inside another #()" => NestedFunction(plain, source, offset),
            var detail when detail.EndsWith(" is not an argument of #()", StringComparison.Ordinal) => UnknownArgument(plain),
            var detail when detail.EndsWith(" has to write it the same way", StringComparison.Ordinal) => TwoNames(plain),
            var detail when detail.StartsWith("#(...) is a function, and ", StringComparison.Ordinal) => CallsAValue(plain, source, offset),
            var detail when detail.StartsWith("#\\", StringComparison.Ordinal) => HashCharacter(plain, source, offset),
            var detail => BadLiteral(plain, source, offset, detail)
        };
    }

    private static Diagnostic NestedFunction(Diagnostic plain, SourceText source, int offset)
    {
        var at = plain.Primary!.At;
        // One inside a $ string is reported where the string starts.
        if (source.Text[offset] == '"' && source.Text.IndexOf("#(", offset, StringComparison.Ordinal) is var inner and > 0)
            at = PositionOf(source.Text, inner);
        return plain with
        {
            Title = "Nested anonymous function",
            Primary = new Label(at, "this #() is inside another, so % could mean either's argument") { Length = 2 },
            Hint = "Write one of them with fn, which names its arguments, as in (fn [x] ...)."
        };
    }

    private static Diagnostic UnknownArgument(Diagnostic plain)
    {
        var text = plain.Primary!.Text!;
        var written = text[..text.IndexOf(' ')];
        var number = written.AsSpan(1);
        return plain with
        {
            Title = "Unknown argument",
            Primary = new Label(plain.Primary.At, $"#() has no argument called {written}") { Length = written.Length },
            Hint = number is "0" ? "Arguments are counted from 1: write %1, or % for short."
                : number.Length > 0 && !number.ContainsAnyExceptInRange('0', '9')
                    ? $"#() takes up to {ReaderFunction.MostArguments} arguments. For more, write (fn [...] ...)."
                    : "Write % or %1 for the first argument, %2 for the second, and %& for the rest of them."
        };
    }

    private static Diagnostic TwoNames(Diagnostic plain) => plain with
    {
        Title = "Two names for one argument",
        Primary = new Label(plain.Primary!.At, "this string writes the argument another way"),
        Hint = "Write % both in the code and in the string, or %1 in both."
    };

    // #(1 2 3), most likely written to be the vector [1 2 3]. The text may not read yet, so its end is found by
    // matching brackets.
    private static Diagnostic CallsAValue(Diagnostic plain, SourceText source, int offset)
    {
        var text = source.Text;
        var at = plain.Primary!.At;
        var called = plain with
        {
            Title = "Nothing to call",
            Primary = new Label(at, "#() calls this, and it is not a function"),
            Text = "#(f x) makes a function that calls f with x.",
            Hint = "A vector is written in square brackets, as in [1 2 3]."
        };

        if (Syntax.Of(text).Around(offset) is not { Closed: true } list
            || Highlighter.MarkerBefore(text, list.Start, SourceReaders.Of(source)) is not (1, false))
            return called;

        var hash = list.Start - 1;

        if (text.AsSpan(hash, list.End - hash).Contains('%'))
            return called with
            {
                Hint = "To have the function give back a vector, put vector first:",
                Fixes =
                [
                    new Fix("Call vector with these", [new Edit(PositionOf(text, hash + 2), 0, "vector ")], Confidence.Likely)
                ]
            };

        return called with
        {
            Hint = "A vector is written in square brackets:",
            Fixes =
            [
                new Fix("Write it as [...]",
                    [new Edit(PositionOf(text, hash), 2, "["), new Edit(PositionOf(text, list.End - 1), 1, "]")],
                    Confidence.Likely)
            ]
        };
    }

    // The fixes are made though the text may not read yet, as there may be more of these further on.
    private static Diagnostic HashCharacter(Diagnostic plain, SourceText source, int offset)
    {
        var at = plain.Primary!.At;
        const string says = " is written ";
        var text = plain.Primary.Text!;
        var split = text.LastIndexOf(says, StringComparison.Ordinal);
        var (old, replacement) = (text[..split], text[(split + says.Length)..]);
        // Whitespace is described, being nothing to show: #\ and it are three characters.
        var named = old.StartsWith("#\\ and ", StringComparison.Ordinal);
        var length = named ? 3 : old.Length;
        return plain with
        {
            Title = "Old character",
            Primary = new Label(at, $"this is written {replacement}") { Length = named ? 2 : length },
            Hint = "Write it as:",
            Fixes = [new Fix($"Write {replacement}", [new Edit(at, length, replacement)], Confidence.Certain)]
        };
    }

    // A way of putting a bracket or quote right, which is offered if the text then reads.
    private readonly record struct Repair(
        string Title, Confidence Confidence, params (int At, int Length, string Text)[] Edits);

    private static IReadOnlyList<Fix> FirstThatReads(SourceText source, IEnumerable<Repair> repairs)
    {
        var text = source.Text;
        foreach (var repair in repairs)
        {
            var fix = new Fix(repair.Title,
                [.. repair.Edits.Select(e => new Edit(PositionOf(text, e.At), e.Length, e.Text))], repair.Confidence);
            try
            {
                SourceReading.ReadAll(Fix.Apply(text, fix.Edits), start: SourceReading.StartOf(source));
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

    private static Diagnostic BadLiteral(Diagnostic plain, SourceText source, int offset, string detail)
    {
        var text = source.Text;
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

        if (detail.StartsWith("Expected an expression after", StringComparison.Ordinal))
            return NothingAfterPrefix(plain, source, offset);
        if (detail.StartsWith("Unknown character name", StringComparison.Ordinal))
            return UnknownCharacter(plain, source, offset, detail);
        if (detail == "Incomplete character literal") return IncompleteCharacter(plain, source, offset);

        return plain with
        {
            Primary = plain.Primary! with { Length = Math.Max(1, TokenEnd(text, offset) - offset) },
            Hint = HintFor(detail)
        };
    }

    private static Diagnostic NothingAfterPrefix(Diagnostic plain, SourceText source, int offset)
    {
        var text = source.Text;
        var length = Math.Max(1, SourceReading.At(source, offset).PrefixLength(text, offset));
        var prefix = text.Substring(offset, length);
        return plain with
        {
            Primary = plain.Primary! with { Length = length },
            Hint = $"Write what the {prefix} applies to right after it, or take the {prefix} out.",
            Fixes = FirstThatReads(source, [new Repair($"Remove the {prefix}", Confidence.Suggestion, (offset, length, ""))])
        };
    }

    private static readonly string[] CharacterNames = ["space", "newline", "tab", "return", "nul"];

    private static Diagnostic UnknownCharacter(Diagnostic plain, SourceText source, int offset, string detail)
    {
        var text = source.Text;
        // The message quotes all of what was written, which may go on past a brace.
        var written = detail[(detail.IndexOf('\'') + 1)..^1];
        var prefix = written[..Scanning.CharacterPrefix(written)];
        var name = written[prefix.Length..];
        var code = name.StartsWith("u{", StringComparison.Ordinal) ? name[2..^1] : null;
        var near = code is null ? Suggest.Similar(name, CharacterNames) : [];
        var meant = code is not null ? $"{prefix}x{code}" : near is [var only] ? prefix + only : null;
        return plain with
        {
            Primary = plain.Primary! with { Length = written.Length },
            Hint = code is not null
                ? $"\\u{{...}} is an escape for strings. A character by its code is {meant}."
                : Suggest.DidYouMean([.. near.Select(n => prefix + n)])
                    ?? $"The named characters are {Suggest.Join([.. CharacterNames.Select(n => prefix + n)], "and")}. "
                    + $"{prefix}x41 gives one by its code.",
            Fixes = meant is null
                ? []
                : FirstThatReads(source,
                    [new Repair($"Write {meant}", Confidence.Likely, (offset, written.Length, meant))])
        };
    }

    private static Diagnostic IncompleteCharacter(Diagnostic plain, SourceText source, int offset)
    {
        var text = source.Text;
        var prefix = text.Substring(offset, Scanning.CharacterPrefix(text.AsSpan(offset)));
        return plain with
        {
            Primary = new Label(plain.Primary!.At, $"no character follows this {prefix}") { Length = prefix.Length },
            Hint = $"Write the character right after the {prefix}, as in {prefix}a. A space is {prefix}space.",
            Fixes = FirstThatReads(source,
                [new Repair($"Write {prefix}space", Confidence.Suggestion, (offset + prefix.Length, 0, "space"))])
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

        const string marker = "for radix ";
        var found = detail.IndexOf(marker, StringComparison.Ordinal);
        if (found < 0) return null;
        var digits = detail.AsSpan(found + marker.Length);
        var radix = int.Parse(digits[..digits.IndexOf(' ')], CultureInfo.InvariantCulture);
        var letters = radix <= 10 ? "" : radix == 11 ? " and a" : $" and a-{(char)('a' + radix - 11)}";
        var numbers = radix == 2 ? "0 and 1" : $"0-{Math.Min(radix, 10) - 1}";
        return $"The digits of radix {radix} are {numbers}{letters}.";
    }

    private static string KindOf(char opener) => opener switch { '(' => "list", '[' => "vector", _ => "map" };

    // What closes the brackets, in the order to type them.
    private static string Closing(IEnumerable<Token> openers) => string.Concat(openers.Select(o => BracketPairs.CloserOf(o.Kind)));

    private static Diagnostic Unterminated(Diagnostic plain, SourceText source, int offset)
    {
        var text = source.Text;
        var open = new Stack<Token>();
        Token? last = null; // the latest token, which a missing bracket would follow
        var closer = BracketPairs.CloserOf(text[offset]); // a set's offset is at its #, which closes with }
        foreach (var token in Tokens(source, offset))
        {
            // What is in a bracket is indented further than the bracket, so a line that starts no further in was not
            // meant to be in it.
            if (token.FirstOnLine && !BracketPairs.IsCloser(token.Kind) && last is { } before
                && open.TryPeek(out var list) && token.Indent <= list.Indent)
            {
                // The outermost of those that the line has left is the one that says most.
                var left = open.Last(l => token.Indent <= l.Indent);
                return plain with
                {
                    Primary = plain.Primary! with { Length = 1 },
                    Secondary = [Missing(before)],
                    Hint = $"Line {token.Line} is indented as if the {KindOf(left.Kind)} opened on line {left.Line} "
                        + "had been closed.",
                    Fixes = FirstThatReads(source, ClosingBrackets(source, before, token.Indent))
                };
            }

            if (BracketPairs.IsOpener(token.Kind)) open.Push(token);
            else if (BracketPairs.IsCloser(token.Kind)) open.TryPop(out _);
            last = token;
        }

        return plain with
        {
            Primary = plain.Primary! with { Length = 1 },
            Secondary = last is { } end ? [Missing(end)] : [],
            Fixes = last is { } final ? FirstThatReads(source, ClosingBrackets(source, final, null)) : []
        };

        Label Missing(Token before) =>
            new(new SourcePosition(before.EndLine, before.EndColumn), $"a {closer} is probably missing here")
                { Length = 1 };
    }

    // The ways brackets that were never closed may be put right: by closing those that the indentation says were left,
    // or by closing what is open at the end.
    private static IEnumerable<Repair> ClosingBrackets(SourceText source, Token before, int? indent)
    {
        // The parser stops at the innermost one left open, and there may be others around it.
        var open = new Stack<Token>();
        var (left, end) = (0, 0);
        var after = before.Offset + before.Length;
        foreach (var token in Tokens(source, 0))
        {
            if (BracketPairs.IsOpener(token.Kind)) open.Push(token);
            else if (BracketPairs.IsCloser(token.Kind)) open.TryPop(out _);
            end = token.Offset + token.Length;
            if (token.Offset != before.Offset) continue;
            left = indent is { } line ? open.Count(l => line <= l.Indent) : 0;
            if (left > 0)
            {
                var closing = Closing(open.Take(left));
                yield return new Repair($"Add the missing {closing}", Confidence.Likely, (after, 0, closing));
            }
        }

        if (open.Count == 0) yield break;

        // More than one bracket may be missing, further on.
        var depth = open.Count;
        var all = Closing(open);
        // Where more than one is open, any of them may have been meant to close sooner.
        yield return new Repair($"Add the missing {all}",
            depth == 1 && left == 0 ? Confidence.Likely : Confidence.Suggestion, (end, 0, all));
    }

    // The stray bracket is at the offset. What it closes too many of is before it.
    private static Diagnostic UnexpectedClose(Diagnostic plain, SourceText source, int offset)
    {
        var text = source.Text;
        plain = plain with { Primary = plain.Primary! with { Length = 1 } };
        var stray = text[offset];
        var open = new Stack<Token>();
        Token? closed = null; // the opening of the latest list to be complete at the top level
        Token? closer = null; // the latest closing bracket
        var after = false;

        IReadOnlyList<Fix> Removing(int at, Confidence confidence) => FirstThatReads(source,
            [new Repair($"Remove the extra {text[at]}", confidence, (at, 1, ""))]);

        foreach (var token in Tokens(source, 0))
        {
            if (token.Offset == offset)
            {
                if (open.TryPeek(out var innermost) && BracketPairs.CloserOf(innermost.Kind) != stray)
                    return Mismatched(plain, source, offset, innermost);
                after = true;
                continue;
            }

            // An indented line outside every list means that one was closed before it was meant to be.
            if (token.FirstOnLine && !BracketPairs.IsCloser(token.Kind) && open.Count == 0 && closed is { } list
                && token.Indent > list.Indent)
            {
                var hint = $"Line {token.Line} is indented as if the {KindOf(list.Kind)} opened on line {list.Line} "
                    + "were still open.";
                return after || closer is not { } extra
                    // The one to remove may not be the one the parser stopped at.
                    ? plain with { Hint = hint, Fixes = Removing(offset, Confidence.Suggestion) }
                    : plain with
                    {
                        Secondary =
                        [
                            new Label(new SourcePosition(extra.Line, extra.Column),
                                $"this {text[extra.Offset]} may be one too many") { Length = 1 }
                        ],
                        Hint = hint,
                        Fixes = Removing(extra.Offset, Confidence.Likely)
                    };
            }

            // Past the stray bracket, only the next line is of interest.
            if (after && token.FirstOnLine) break;
            if (after) continue;

            if (BracketPairs.IsOpener(token.Kind)) open.Push(token);
            else if (BracketPairs.IsCloser(token.Kind))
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

    // The closing bracket at the offset is not the kind that the innermost open one needs.
    private static Diagnostic Mismatched(Diagnostic plain, SourceText source, int offset, Token opener)
    {
        var text = source.Text;
        var (stray, wanted) = (text[offset], BracketPairs.CloserOf(opener.Kind));
        var opening = text[opener.Offset];
        return plain with
        {
            Title = "Mismatched bracket",
            Primary = plain.Primary! with { Text = $"this {stray} does not close the {opening}" },
            Secondary =
            [
                new Label(new SourcePosition(opener.Line, opener.Column), $"this {opening} needs a {wanted}")
                    { Length = 1 }
            ],
            Hint = $"Close the {opening} with {wanted} before anything else is closed.",
            Fixes = FirstThatReads(source,
            [
                new Repair($"Replace {stray} with {wanted}", Confidence.Likely, (offset, 1, wanted.ToString())),
                new Repair($"Add the missing {wanted}", Confidence.Likely, (offset, 0, wanted.ToString())),
                new Repair($"Remove the extra {stray}", Confidence.Suggestion, (offset, 1, ""))
            ])
        };
    }

    private static Diagnostic UnterminatedString(Diagnostic plain, SourceText source, int offset)
    {
        var text = source.Text;
        plain = plain with { Primary = plain.Primary! with { Length = 1 } };
        if (text.EndsWith("\\\"", StringComparison.Ordinal) || text.AsSpan().TrimEnd().EndsWith("\\\")"))
            plain = plain with { Hint = "The \\\" near the end is a quote inside the string, so it does not end it." };

        // After a \" near the end, a backslash may have been what was meant, so nothing is proposed.
        if (plain.Hint is null) plain = plain with { Fixes = FirstThatReads(source, ClosingString(text, offset)) };

        // A missing quote pairs the later ones wrongly, leaving the last of them as the one never closed.
        foreach (var token in Tokens(source, 0))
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
    private static IEnumerable<Token> Tokens(SourceText source, int start)
    {
        var text = source.Text;
        var readers = SourceReaders.Of(source);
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
            if (readers.At(i).IsBlank(c)) MoveTo(i + 1);
            else if (c == ';')
            {
                var newline = text.IndexOf('\n', i);
                MoveTo(newline < 0 ? text.Length : newline);
            }
            else if (c == '#' && next == '|') MoveTo(Scanning.EndOfBlockComment(text, i));
            else
            {
                var (at, atLine, atColumn, atIndent) = (i, line, column, indent);
                var bracket = BracketPairs.IsOpener(c) || BracketPairs.IsCloser(c);
                var kind = bracket || c == '"' ? c : 'a';
                MoveTo(c switch
                {
                    _ when bracket => i + 1,
                    _ when readers.At(i).PrefixLength(text, i) is var prefix and > 0 => i + prefix,
                    '"' => StringEnd(text, i),
                    _ => TokenEnd(text, i)
                });
                var first = atLine != lastLine;
                lastLine = line;
                yield return new Token(kind, at, atLine, atColumn, atIndent, first, line, column, i - at);
            }
        }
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
        // The character after \ is part of it, even if it is a bracket.
        var prefix = Scanning.CharacterPrefix(text.AsSpan(start));
        var from = Math.Min(start + (prefix > 0 ? prefix + 1 : 1), text.Length);
        return Scanning.EndOfName(text, start, from, AfterToken);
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
