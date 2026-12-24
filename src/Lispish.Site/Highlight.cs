using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Lispish.Site;

/// <summary>
/// Colours code that is not Lispish roughly, by what each piece looks like, so that an example of it is easier to read.
/// It does not parse, so it is wrong now and then, which is what a reader of a short example can forgive.
/// </summary>
public static partial class Highlight
{
    /// <summary>The code as HTML, with its pieces in spans of class tok-*. A language not known is only escaped.</summary>
    public static string Html(string language, string code) => language switch
    {
        "csharp" => Colour(CSharpPieces, code, CSharpClass),
        // Common Lisp's strings, comments, numbers and characters are close enough to Clojure's to colour the same way.
        "clojure" or "commonlisp" => Colour(ClojurePieces, code, ClojureClass),
        "sh" or "bash" or "shell" => Colour(ShellPieces, code, ShellClass),
        "repl" => Repl(code),
        "json" => Colour(JsonPieces, code, ShellClass),
        "js" => Colour(ScriptPieces, code, (piece, _) => Word(piece, ScriptKeywords)),
        "lua" => Colour(LuaPieces, code, (piece, _) => Word(piece, LuaKeywords)),
        _ => WebUtility.HtmlEncode(code)
    };

    private static readonly HashSet<string> Keywords = new(
        ("abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do " +
         "double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal " +
         "is lock long namespace new null object operator out override params private protected public readonly record ref return " +
         "sbyte sealed short sizeof static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort " +
         "using var virtual void volatile when where while with yield").Split(' '));

    [GeneratedRegex("""
        (?<comment>//[^\n]*|/\*.*?\*/)
        |(?<string>(?:\$@|@\$|\$|@)?"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)+')
        |(?<number>\b\d[\d_]*(?:\.\d+)?(?:[eE][+-]?\d+)?[a-zA-Z]*\b)
        |(?<word>\b[A-Za-z_]\w*\b)
        """, RegexOptions.Singleline | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex CSharpPieces { get; }

    [GeneratedRegex("""
        (?<comment>;[^\n]*)
        |(?<string>"(?:[^"\\]|\\.)*")
        |(?<keyword>::?[^\s()\[\]{}",;]+)
        |(?<char>\\(?:newline|space|tab|.))
        |(?<number>(?<![\w-])[+-]?\d[\d.]*[NM]?(?![\w-]))
        |(?<head>(?<=\()[^\s()\[\]{}",;]+)
        """, RegexOptions.Singleline | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex ClojurePieces { get; }

    [GeneratedRegex("""
        (?<comment>(?<=^|\s)\#[^\n]*)
        |(?<string>"(?:[^"\\]|\\.)*"|'[^']*')
        |(?<number>\$\{?\w+\}?)
        |(?<type>(?<=^|\s)--?[\w][^\s=]*(?:=\S*)?|(?<=\s)--(?=\s|$))
        |(?<head>(?<=^|\|\s*|&&\s*|;\s*)[\w./~-]+)
        """, RegexOptions.Multiline | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex ShellPieces { get; }

    // With the comments that editors allow in their settings. A string that names a member is coloured as a head is.
    [GeneratedRegex("""
        (?<comment>//[^\n]*|/\*.*?\*/)
        |(?<head>"(?:[^"\\\n]|\\.)*"(?=\s*:))
        |(?<string>"(?:[^"\\\n]|\\.)*")
        |(?<number>-?\b\d+(?:\.\d+)?(?:[eE][+-]?\d+)?\b)
        |(?<keyword>\b(?:true|false|null)\b)
        """, RegexOptions.Singleline | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex JsonPieces { get; }

    private static readonly HashSet<string> ScriptKeywords = new(
        ("async await break case catch class const continue default delete else export extends false finally for from " +
         "function if import in instanceof let new null of return super switch this throw true try typeof undefined var " +
         "void while yield").Split(' '));

    [GeneratedRegex("""
        (?<comment>//[^\n]*|/\*.*?\*/)
        |(?<string>"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)*'|`(?:[^`\\]|\\.)*`)
        |(?<number>\b\d[\d_]*(?:\.\d+)?\b)
        |(?<word>\b[A-Za-z_]\w*\b)
        """, RegexOptions.Singleline | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex ScriptPieces { get; }

    private static readonly HashSet<string> LuaKeywords = new(
        ("and break do else elseif end false for function goto if in local nil not or repeat return then true until " +
         "while").Split(' '));

    [GeneratedRegex("""
        (?<comment>--[^\n]*)
        |(?<string>"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)*')
        |(?<number>\b\d+(?:\.\d+)?\b)
        |(?<word>\b[A-Za-z_]\w*\b)
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex LuaPieces { get; }

    // A word is coloured where it is a keyword of its language, and every other piece by what it is.
    private static string? Word(Match piece, HashSet<string> keywords) => piece.Groups["word"].Success
        ? keywords.Contains(piece.Value) ? "tok-keyword" : null
        : ShellClass(piece, "");

    private static string? ShellClass(Match piece, string code) => piece.Groups.Keys
        .Where(name => name != "0" && piece.Groups[name].Success).Select(name => $"tok-{name}").First();

    // A session of the terminal REPL: what is typed after the prompt is Lispish, and the rest is what it printed.
    private static string Repl(string code) => string.Join('\n', code.Split('\n').Select(line =>
        line.StartsWith("lispish> ", StringComparison.Ordinal)
            ? "<span class=\"tok-prompt\">lispish&gt;</span> " + ExampleHtml.Code(line["lispish> ".Length..])
            : line.Length == 0 ? "" : $"<span class=\"tok-output\">{WebUtility.HtmlEncode(line)}</span>"));

    private static string? CSharpClass(Match piece, string code)
    {
        var group = piece.Groups.Keys.Where(name => name != "0" && piece.Groups[name].Success).First();
        if (group != "word") return $"tok-{group}";
        if (Keywords.Contains(piece.Value)) return "tok-keyword";
        var called = piece.Index + piece.Length < code.Length && code[piece.Index + piece.Length] == '(';
        return char.IsUpper(piece.Value[0]) && !called ? "tok-type" : null;
    }

    private static string? ClojureClass(Match piece, string code) => piece.Groups.Keys
        .Where(name => name != "0" && piece.Groups[name].Success)
        .Select(name => name switch { "char" => "tok-string", var other => $"tok-{other}" })
        .First();

    private static string Colour(Regex pieces, string code, Func<Match, string, string?> classify)
    {
        var html = new StringBuilder();
        var at = 0;
        foreach (Match piece in pieces.Matches(code))
        {
            html.Append(WebUtility.HtmlEncode(code[at..piece.Index]));
            var name = classify(piece, code);
            var text = WebUtility.HtmlEncode(piece.Value);
            html.Append(name is null ? text : $"<span class=\"{name}\">{text}</span>");
            at = piece.Index + piece.Length;
        }

        return html.Append(WebUtility.HtmlEncode(code[at..])).ToString();
    }
}
