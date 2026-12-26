using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Lispish.Rewrite;

internal static partial class CSharpFile
{
    public static FileRewrite Rewrite(string source, Options? options = null, bool commonLisp = false)
    {
        var edits = new List<Edit>();
        var notes = new List<Note>();
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        foreach (var node in root.DescendantNodes())
        {
            var literal = node switch
            {
                LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression)
                                               || l.IsKind(SyntaxKind.Utf8StringLiteralExpression) =>
                    Decode(source, l.SpanStart, l.Span.End, []),
                InterpolatedStringExpressionSyntax i =>
                    Decode(source, i.SpanStart, i.Span.End,
                        [.. i.Contents.OfType<InterpolationSyntax>().Select(h => Hole(source, i, h))]),
                _ => null
            };
            if (literal is null || IsRegularExpression(node)) continue;
            if (node is LiteralExpressionSyntax plain && plain.IsKind(SyntaxKind.StringLiteralExpression)
                && literal.Code != plain.Token.ValueText)
            {
                notes.Add(new Note(plain.SpanStart, NoteKind.LeftLiteral, "a literal that the tool decodes wrongly, so it is left"));
                continue;
            }

            Literal(literal, node.SpanStart, options ?? Options.All, commonLisp, edits, notes);
        }

        return FileRewrite.From(source, edits, notes);
    }

    // Where #\d is a number sign and a digit, not a character.
    private static bool IsRegularExpression(SyntaxNode literal) =>
        literal.Parent is AttributeArgumentSyntax { Parent.Parent: AttributeSyntax attribute }
        && attribute.Name.ToString().EndsWith("GeneratedRegex", StringComparison.Ordinal)
        || literal.Parent is ArgumentSyntax { Parent.Parent: ObjectCreationExpressionSyntax creation }
        && creation.Type.ToString().EndsWith("Regex", StringComparison.Ordinal);

    private static void Literal(
        Embedded literal, int at, Options options, bool commonLisp, List<Edit> edits, List<Note> notes)
    {
        var code = literal.Code;
        var looksOld = Detection.LooksOld(code);
        if (!StartsAsCode().IsMatch(code))
        {
            if (looksOld) notes.Add(new Note(at, NoteKind.NotCode, "a literal mentions the old syntax but is not code; left"));
            return;
        }

        if (code.Contains('`') && ReadsAsProse(code))
        {
            if (looksOld || code.Contains(','))
                notes.Add(new Note(at, NoteKind.LeftLiteral, "a literal with backquotes reads as prose and is left"));
            return;
        }

        var before = edits.Count;
        var inner = new List<Note>();
        var guessed = !commonLisp && Detection.LooksCommonLisp(code)
                      && !code.Contains("(require lispish.common-lisp", StringComparison.Ordinal);
        commonLisp |= Detection.LooksCommonLisp(code);
        var read = literal.Rewrite(options, commonLisp, edits, inner);
        if (!read && Detection.LooksUnfinished(code))
        {
            inner.Clear();
            read = literal.Rewrite(options, commonLisp, edits, inner, partial: true);
            if (edits.Count > before)
                notes.Add(new Note(at, NoteKind.UnfinishedLiteral, "unfinished code was rewritten: check it"));
        }

        if (edits.Count > before) notes.AddRange(inner);
        else if (guessed && looksOld)
            notes.Add(new Note(at, NoteKind.CommonLispCheck,
                "a literal is left as Common Lisp, though it does not require it: check it"));
        else if (inner.Any(n => n.Kind is NoteKind.NotWrittenOut or NoteKind.BareComma)
                 || looksOld && !(read && commonLisp && inner.Count == 0))
        {
            var why = inner.Count > 0 ? inner[0].Message : "nothing to rewrite";
            notes.Add(new Note(at, NoteKind.LeftLiteral, $"a literal seems to have the old syntax and is left: {why}"));
        }
    }

    // English that quotes names with backquotes can be read as code: a word among the forms, or a backquote that
    // closes what another opened.
    private static bool ReadsAsProse(string code)
    {
        IReadOnlyList<Node> nodes;
        try
        {
            nodes = Reader.Read(code, out _, partial: true);
        }
        catch (ReadException)
        {
            return !code.TrimStart().StartsWith('(');
        }

        return nodes.Count > 1 && nodes.Any(n => n.Kind == NodeKind.Atom)
               || nodes.Any(n => Closes(n, code));
    }

    private static bool Closes(Node node, string code) =>
        node.Prefix == "`" && node.End < code.Length && code[node.End] == '`'
        || node.Children.Any(child => Closes(child, code));

    private static (int Start, int End) Hole(
        string source, InterpolatedStringExpressionSyntax literal, InterpolationSyntax hole)
    {
        // With $$ the hole's braces are doubled, and the node takes in only the innermost of them.
        var (start, end) = (hole.SpanStart, hole.Span.End);
        var dollars = source.AsSpan(literal.SpanStart).IndexOfAnyExcept('$', '@');
        var braces = source.AsSpan(literal.SpanStart, dollars).Count('$');
        for (var i = 1; i < braces && start > 0 && source[start - 1] == '{'; i++) start--;
        for (var i = 1; i < braces && end < source.Length && source[end] == '}'; i++) end++;
        return (start, end);
    }

    private static Embedded? Decode(string source, int start, int end, List<(int Start, int End)> holes)
    {
        var at = start;
        var interpolated = false;
        var verbatim = false;
        for (; source[at] is '$' or '@'; at++)
        {
            interpolated |= source[at] == '$';
            verbatim |= source[at] == '@';
        }

        var quotes = 0;
        while (at + quotes < end && source[at + quotes] == '"') quotes++;
        if (source.AsSpan(start, end - start).EndsWith("u8")) end -= 2;
        if (quotes >= 3) return Raw(source, at + quotes, end - quotes, holes);

        var (from, to) = (at + 1, end - 1);
        var newline = NewLineOf(source);
        Func<string, string> escape = verbatim
            ? s => s.Replace("\"", "\"\"").ReplaceLineEndings(newline)
            : s => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        if (interpolated)
        {
            var plain = escape;
            escape = s => plain(s).Replace("{", "{{").Replace("}", "}}");
        }

        var result = new Embedded(from, escape);
        for (var i = from; i < to;)
        {
            if (holes.FirstOrDefault(h => h.Start == i) is { End: > 0 } hole)
            {
                result.AddHole(hole.Start, hole.End);
                i = hole.End;
            }
            else if (interpolated && source[i] is '{' or '}' && source[i + 1] == source[i])
            {
                result.Add(source[i], i, i += 2);
            }
            else if (verbatim && source[i] == '"')
            {
                result.Add('"', i, i += 2);
            }
            else if (!verbatim && source[i] == '\\')
            {
                var (value, length) = Escape(source.AsSpan(i));
                foreach (var c in value) result.Add(c, i, i + length);
                i += length;
            }
            else result.Add(source[i], i, ++i);
        }

        return result;
    }

    private static string NewLineOf(string source) => source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    private static (string Value, int Length) Escape(ReadOnlySpan<char> text)
    {
        string? simple = text[1] switch
        {
            'n' => "\n", 't' => "\t", 'r' => "\r", '0' => "\0", 'a' => "\a", 'b' => "\b", 'f' => "\f", 'v' => "\v",
            'e' => "\u001b", '\\' => "\\", '"' => "\"", '\'' => "'", _ => null
        };
        if (simple is not null) return (simple, 2);

        var most = text[1] == 'U' ? 8 : 4;
        var digits = 0;
        while (digits < most && 2 + digits < text.Length && char.IsAsciiHexDigit(text[2 + digits])) digits++;
        var code = int.Parse(text.Slice(2, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return (text[1] == 'U' ? char.ConvertFromUtf32(code) : ((char)code).ToString(), 2 + digits);
    }

    // The lines of a raw literal on their own lose the indentation of the closing quotes.
    private static Embedded Raw(string source, int from, int to, List<(int Start, int End)> holes)
    {
        var prefix = "";
        var multiline = source.AsSpan(from, to - from).TrimStart(" \t\r").StartsWith("\n");
        if (multiline)
        {
            var last = source.LastIndexOf('\n', to - 1);
            prefix = source[(last + 1)..to];
            to = source[last - 1] == '\r' ? last - 1 : last;
            from = source.IndexOf('\n', from) + 1;
        }

        var newline = NewLineOf(source);
        var result = new Embedded(from, multiline
            ? s => s.ReplaceLineEndings("\n").Replace("\n", newline + prefix)
            : s => s.ReplaceLineEndings(" "));
        var lineStart = true;
        for (var i = from; i < to;)
        {
            if (lineStart)
            {
                for (var k = 0; k < prefix.Length && i < to && source[i] == prefix[k]; k++) i++;
                lineStart = false;
                if (i >= to) break;
            }

            if (holes.FirstOrDefault(h => h.Start == i) is { End: > 0 } hole)
            {
                result.AddHole(hole.Start, hole.End);
                i = hole.End;
                continue;
            }

            lineStart = multiline && source[i] == '\n';
            result.Add(source[i], i, ++i);
        }

        return result;
    }

    [GeneratedRegex(@"\A\s*(;[^\n]*\n\s*)*(\(|'[(#]|`|#\(|#\\)")]
    private static partial Regex StartsAsCode();
}
