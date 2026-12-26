using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Lispish.Rewrite;

/// <summary>Rewrites the string literals of a C# file that hold Lispish.</summary>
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
            if (literal is null) continue;
            if (node is LiteralExpressionSyntax plain && plain.IsKind(SyntaxKind.StringLiteralExpression)
                && literal.Code != plain.Token.ValueText)
            {
                notes.Add(new Note(plain.SpanStart, "a literal that the tool decodes wrongly, so it is left"));
                continue;
            }

            Literal(literal, node.SpanStart, options ?? Options.All, commonLisp, edits, notes);
        }

        return FileRewrite.From(source, edits, notes);
    }

    private static void Literal(
        Embedded literal, int at, Options options, bool commonLisp, List<Edit> edits, List<Note> notes)
    {
        var code = literal.Code;
        var looksOld = LooksOld().IsMatch(code);
        if (!StartsAsCode().IsMatch(code))
        {
            if (looksOld) notes.Add(new Note(at, "a literal mentions the old syntax but is not code; left"));
            return;
        }

        var before = edits.Count;
        var inner = new List<Note>();
        commonLisp |= CommonLisp().IsMatch(code);
        var comma = false;
        bool Accept(Rewritten rewritten)
        {
            comma = !code.Contains('`') && rewritten.Edits.Count > 0
                                        && rewritten.Edits.All(e => e.Category == Category.Unquote);
            return !comma;
        }

        var read = literal.Rewrite(options, commonLisp, edits, inner, Accept);
        if (!read && UnfinishedOldForm().IsMatch(code))
        {
            inner.Clear();
            read = literal.Rewrite(options, commonLisp, edits, inner, Accept, partial: true);
            if (edits.Count > before) notes.Add(new Note(at, "unfinished code was rewritten: check it"));
        }
        if (edits.Count > before) notes.AddRange(inner);
        else if (comma || inner.Any(n => n.Message.Contains("not written out"))
                 || looksOld && !(read && commonLisp && inner.Count == 0))
        {
            var why = inner.Count > 0 ? inner[0].Message : read ? "nothing to rewrite" : "a comma without a backquote";
            notes.Add(new Note(at, $"a literal seems to have the old syntax and is left: {why}"));
        }
    }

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
        Func<string, string> escape = verbatim
            ? s => s.Replace("\"", "\"\"")
            : s => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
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

        var result = new Embedded(from, multiline
            ? s => s.Replace("\n", "\n" + prefix)
            : s => s.Replace("\n", " "));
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

    [GeneratedRegex(@"\((define|define-async|lambda|async-lambda|=>)[\s)]|\((let|when-let|if-let|doseq|dotimes|using) \(|\((defmacro|defrecord) [^\s()]+ \(|#\(|#\\\S")]
    private static partial Regex LooksOld();

    [GeneratedRegex(@"\A\s*\(.*?(?<=\()(define|define-async|lambda|async-lambda|let|when-let|if-let|doseq|dotimes|using|defmacro|defrecord) |\A\((define|define-async|lambda|async-lambda|let|when-let|if-let|doseq|dotimes|using|defmacro|defrecord) ", RegexOptions.Singleline)]
    private static partial Regex UnfinishedOldForm();

    [GeneratedRegex(@"\((defun|defparameter|defvar|setf|defstruct) ")]
    private static partial Regex CommonLisp();
}
