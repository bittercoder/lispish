using System.Text.RegularExpressions;

namespace Lispish.Tests;

/// <summary>A rule of the writing-errors skill that an error breaks, and what shows it.</summary>
public sealed record Violation(string Rule, string Found);

/// <summary>
/// What the writing-errors skill asks of every error, as far as a program can tell. A new rule added here applies to
/// every case in ErrorCases.
/// </summary>
public static partial class ErrorCriteria
{
    private const int MaxTitle = 60;

    /// <param name="source">The program, whose own words are not leaks.</param>
    /// <param name="output">What the user was shown.</param>
    /// <param name="files">The files of the program.</param>
    /// <param name="hasNextStep">Whether every diagnostic shown has a hint or says what was expected.</param>
    /// <param name="escaped">The exception that got out of the script runner, if one did.</param>
    public static IReadOnlyList<Violation> Check(
        string source, string output, IReadOnlyList<string> files, bool hasNextStep, string? escaped = null)
    {
        var found = new List<Violation>();
        void Broken(string rule, string what) { if (found.All(v => v.Rule != rule)) found.Add(new(rule, what)); }

        if (escaped is not null) Broken("crash", escaped);
        if (output.Length == 0)
        {
            if (escaped is null) Broken("silent", "nothing was reported");
            return found;
        }

        var lines = output.ReplaceLineEndings("\n").Split('\n');
        // What is wrong with a command line is said in a line, with how the program is used below it.
        if (CommandLineUse().IsMatch(lines[0]) && lines.Length > 1 && lines[1].StartsWith("usage: ")) return found;
        var calledFrom = false;
        var usesDotNet = DotNetUse().IsMatch(source);
        foreach (var line in lines)
        {
            // The program's own lines say what they like, and a location is where a path belongs.
            if (SourceLine().IsMatch(line)) continue;
            calledFrom = line == "Called from:" || (calledFrom && (line.Length == 0 || line.StartsWith("    ")));
            if (StackLine().IsMatch(line)) Broken("stack-trace", line);
            if (LibraryPath().IsMatch(line)
                || Libraries.Value.Any(name => !files.Contains(name) && Regex.IsMatch(line, $@"(?<![\w-]){Regex.Escape(name)}")))
                Broken("library-path", line);
            if (calledFrom || line.Contains("┌─")) continue;
            if (AbsolutePath().IsMatch(line)) Broken("absolute-path", line);
            foreach (var (rule, pattern) in new[] { ("percent-name", PercentName()), ("clr-name", ClrName()) })
            foreach (Match match in pattern.Matches(line))
                if (!source.Contains(match.Value) && !(usesDotNet && NetNamespace().IsMatch(match.Value)))
                    Broken(rule, line);
            if (DotNetWording().IsMatch(line)) Broken("dotnet-wording", line);
            if (line.Contains("this is a value")) Broken("clr-name", line);
        }

        // What lispish check warns of is shown as an editor has it: what is wrong is the first line, and there is no
        // label, nor always anything to do about it. Only where it is has to be shown.
        var checking = lines.Any(l => l.StartsWith("warning: ")) && !lines.Any(l => l.StartsWith("error: "));
        var titles = lines.Where(l => l.StartsWith("error: ")).Select(l => l["error: ".Length..]).ToList();
        if (titles.Count == 0 && !checking) Broken("title", "no line starts with error:");
        if (titles.Count > 1) Broken("one-error", string.Join(" | ", titles));
        foreach (var title in titles)
        {
            var expansion = Expansion().Match(title);
            if (expansion.Success && !source.Contains("(" + expansion.Groups[1].Value)) Broken("expansion", title);
            var kind = Expansion().Replace(title, "");
            if (kind.Length > MaxTitle || kind.Contains('(') || kind.Contains('"') || kind.Contains(": "))
                Broken("title", title);
        }

        // A file of a package is one that the reader can have opened too, as a library's author does.
        if (!lines.Any(l => files.Any(file => Regex.IsMatch(l, $@"┌─ {Regex.Escape(file)}:\d+:\d+")) || InPackage().IsMatch(l)))
            Broken("location", "no line of the program is shown");
        if (!lines.Any(l => Caret().IsMatch(l))) Broken("caret", "nothing is underlined with ^");
        else if (!checking && !lines.Any(l => Labelled().IsMatch(l))) Broken("label", "nothing is written under the ^");
        if (!checking && !hasNextStep) Broken("next-step", "no hint, and nothing said to be expected");
        return found;
    }

    private static readonly Lazy<string[]> Libraries = new(() =>
        [.. EmbeddedSources.All().Select(id => id[(id.LastIndexOf('/') + 1)..]).Append("web.lsp")]);

    [GeneratedRegex(@"^lispish(-web)?: .")] private static partial Regex CommandLineUse();
    // A program that calls .NET itself may be told .NET's names for its types.
    [GeneratedRegex(@"\bSystem\.[A-Z]|\(\.[A-Za-z]|[\w\-]\.[A-Z]\w*")] private static partial Regex DotNetUse();
    [GeneratedRegex(@"^(System|Microsoft)\.")] private static partial Regex NetNamespace();
    [GeneratedRegex(@"^\s*\d+ │")] private static partial Regex SourceLine();
    [GeneratedRegex(@"^\s+at [\w.<>+`\[\]]+\(|Unhandled exception|--- End of ")] private static partial Regex StackLine();
    [GeneratedRegex(@"lib/core|lispish-embedded|\.cs:(line )?\d")]
    private static partial Regex LibraryPath();
    [GeneratedRegex(@"(?<![\w.:~])(/(Users|home|private|tmp|var)/|[A-Z]:\\)")] private static partial Regex AbsolutePath();
    [GeneratedRegex(@"(?<![\w~\d%])%[a-zA-Z][\w\-!?*]*")] private static partial Regex PercentName();
    [GeneratedRegex(@"\b(System|Microsoft|Lispish|LispishDefined)\.[A-Z]\w*|\b\w+Exception\b|\b(Int|Long|Double|Bool|String|Keyword|Nil|Closure|DotNetObject|SExpr)Value\b|\bBuiltinFunction\b|\bSExprBase\b|`\d")]
    private static partial Regex ClrName();
    [GeneratedRegex(@"\(Parameter '|Object reference not set|Unable to cast|Index was out of range|Index \(zero based\)|Value cannot be null|Specified argument|was not present in the dictionary|Sequence contains no|Operation is not valid")]
    private static partial Regex DotNetWording();
    [GeneratedRegex(@"\(in expansion of ([^)]+)\)")] private static partial Regex Expansion();
    [GeneratedRegex(@"┌─ package:\S+\.lsp:\d+:\d+")] private static partial Regex InPackage();
    [GeneratedRegex(@"│ .*\^")] private static partial Regex Caret();
    [GeneratedRegex(@"│ .*\^ \S")] private static partial Regex Labelled();
}
