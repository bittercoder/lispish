using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Lispish.Tests;

/// <summary>
/// A place in the source that raises an error: a throw in C#, or a raise-error, check-arg, check-on-error or throw in a
/// library. The key names it by its file and what it says, so that it stays the same when lines move.
/// </summary>
public sealed record RaiseSite(string Key, string File, int Line, int Column, int EndLine, int EndColumn)
{
    public bool IsReachedBy(Hit hit)
    {
        if (!(hit.File == File || hit.File.EndsWith("/" + File, StringComparison.Ordinal))) return false;
        if (hit.Column == 0) return hit.Line >= Line && hit.Line <= EndLine; // a line of C#
        return (hit.Line, hit.Column).CompareTo((Line, Column)) >= 0
            && (hit.Line, hit.Column).CompareTo((EndLine, EndColumn)) < 0;
    }
}

public static partial class RaiseSites
{
    private const int KeyLength = 160;

    public const string NeedsExactLines =
        "Needs an unoptimized build of Lispish: an optimized one does not keep the line a throw is on. The Debug run checks it.";

    // An optimized frame can give the method's first line or none, so a case that does reach a site looks as if it did not.
    public static bool LinesAreExact =>
        typeof(Evaluator).Assembly.GetCustomAttribute<DebuggableAttribute>() is { IsJITOptimizerDisabled: true };

    // The projects whose errors a program's author sees.
    private static readonly string[] Projects = 
        ["src/Lispish", "src/Lispish.Abstractions", "src/Lispish.Web", "src/Lispish.Playground"];

    private static readonly string[] Raisers = ["raise-error", "check-arg", "check-on-error", "throw"];

    /// <summary>
    /// The files that only run with DuckDB loaded, whose sites the cases of Lispish.Duck.Tests have to reach instead.
    /// </summary>
    public static readonly string[] DuckOnly =
        ["src/Lispish/Evaluator.DuckEngine.cs", "src/Lispish/Frames/ArrowFrames.cs"];

    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    public static IReadOnlyList<RaiseSite> All() => [.. Every().Where(s => !DuckOnly.Contains(s.File))];

    public static IReadOnlyList<RaiseSite> OfDuckOnly() => [.. Every().Where(s => DuckOnly.Contains(s.File))];

    private static IReadOnlyList<RaiseSite> Every()
    {
        var root = Root();
        var sites = Projects
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root, project), "*.*", SearchOption.AllDirectories))
            .Select(path => (Path: path, Name: Path.GetRelativePath(root, path).Replace('\\', '/')))
            .Where(f => !f.Name.Contains("/bin/") && !f.Name.Contains("/obj/"))
            // The language server and the debug adapter report to an editor, over their protocols.
            .Where(f => !f.Name.Contains("/LanguageServer/") && !f.Name.Contains("/DebugAdapter/"))
            // The type tables hold signatures written like calls, and run nothing.
            .Where(f => !(f.Name.Contains("/Typing/") && f.Name.EndsWith(".lsp", StringComparison.Ordinal)))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .SelectMany(f => f.Name.EndsWith(".cs", StringComparison.Ordinal) ? InCSharp(f.Name, File.ReadAllText(f.Path))
                : f.Name.EndsWith(".lsp", StringComparison.Ordinal) ? InLispish(f.Name, File.ReadAllText(f.Path))
                : []);
        return Numbered(sites);
    }

    /// <summary>The file a position in a library that ships inside Lispish is in.</summary>
    public static string FileOf(string positionFile) => positionFile
        .Replace(EmbeddedSources.Scheme + "/core/", "src/Lispish/lib/core/")
        .Replace(EmbeddedSources.Scheme + "/lib/", "src/Lispish/lib/")
        .Replace('\\', '/');

    /// <summary>Tells apart sites in a file that say the same.</summary>
    public static IReadOnlyList<RaiseSite> Numbered(IEnumerable<RaiseSite> sites)
    {
        var seen = new Dictionary<string, int>();
        return [.. sites.Select(site =>
        {
            var n = seen[site.Key] = seen.GetValueOrDefault(site.Key) + 1;
            return n == 1 ? site : site with { Key = $"{site.Key} #{n}" };
        })];
    }

    public static IEnumerable<RaiseSite> InCSharp(string file, string text)
    {
        var code = Blank(text);
        foreach (Match match in Throw().Matches(code))
        {
            var at = match.Index;
            // What is caught and thrown on is raised somewhere else.
            if (Rethrow().Match(code, at) is { Success: true }) continue;

            var start = at;
            while (start > 0 && code[start - 1] is not (';' or '{' or '}')
                   && !(code[start - 1] == ',' && code[start..at].Contains("=>")))
                start--;
            while (start < at && char.IsWhiteSpace(code[start])) start++;

            var (end, depth, said) = (at, 0, 0);
            for (; end < code.Length; end++)
            {
                var c = code[end];
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}')
                {
                    if (--depth < 0) break;
                    if (depth == 0 && c == ')' && said == 0) said = end + 1;
                }
                else if (depth == 0 && c is ';' or ',') break;
            }

            var key = Collapsed(text[at..(said == 0 ? end : said)]);
            yield return new RaiseSite($"{file} | {key}", file, LineOf(text, start), 0, LineOf(text, end), 0);
        }
    }

    public static IEnumerable<RaiseSite> InLispish(string file, string text)
    {
        var found = new List<RaiseSite>();
        foreach (var expression in Parser.ParseAll(text)) Walk(expression);
        return found;

        void Walk(SExprBase expression)
        {
            if (expression is List { IsEmpty: false } list)
            {
                // check-arg, and %check-each which is made of it, raise where they are used.
                if (list.First is Symbol { Name: "defmacro" } && list.Count > 1
                    && list[1] is Symbol { Name: "check-arg" or "%check-each" })
                    return;
                if (list.First is Symbol { Name: var head } && Raisers.Contains(head) && list.Position.IsKnown)
                {
                    var from = Offset(text, list.Position.Line, list.Position.Column);
                    var to = Parser.EndOfExpression(text, from) ?? from + 1;
                    var last = text.LastIndexOf('\n', to - 1);
                    found.Add(new RaiseSite($"{file} | {Collapsed(text[from..to])}", file,
                        list.Position.Line, list.Position.Column, LineOf(text, to - 1), to - last));
                }
            }

            IEnumerable<SExprBase> children = expression switch
            {
                List items => items,
                VectorValue vector => vector.Items,
                SetValue set => set.Items,
                MapValue map => map.Items.SelectMany(entry => new[] { entry.Key, entry.Value }),
                _ => []
            };
            foreach (var child in children) Walk(child);
        }
    }

    private static string Collapsed(string code)
    {
        var one = Spaces().Replace(code, " ").Trim();
        return one.Length <= KeyLength ? one : one[..KeyLength];
    }

    private static int LineOf(string text, int index) => text.AsSpan(0, Math.Min(index, text.Length)).Count('\n') + 1;

    private static int Offset(string text, int line, int column)
    {
        var at = 0;
        for (var i = 1; i < line; i++) at = text.IndexOf('\n', at) + 1;
        return at + column - 1;
    }

    // C# with its comments and the insides of its strings blanked, so that only code is searched.
    private static string Blank(string text)
    {
        var code = new StringBuilder(text);
        foreach (Match match in NotCode().Matches(text))
            for (var i = match.Index; i < match.Index + match.Length; i++)
                if (code[i] != '\n') code[i] = ' ';
        return code.ToString();
    }

    [GeneratedRegex(""""//[^\n]*|/\*[\s\S]*?\*/|\$*"""[\s\S]*?"""|(\$@|@\$|@)"(""|[^"])*"|\$"(\\.|\{\{|\{([^{}"]|"(\\.|[^"\\])*"|\{[^{}]*\})*\}|[^"\\{])*"|"(\\.|[^"\\\n])*"|'(\\.|[^'\\\n])+'"""")]
    private static partial Regex NotCode();
    [GeneratedRegex(@"\bthrow\b")] private static partial Regex Throw();
    [GeneratedRegex(@"\Gthrow(\s*;|\s+e\s*;|\s+e\.\w+\()")] private static partial Regex Rethrow();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
