using System.Collections.Concurrent;
using System.Text;
using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

/// <summary>
/// What check, strict mode and the editors find in every .lsp file of the repository, so that a change to any finding
/// shows in the diff of <c>Goldens/</c>. A line starts with <c>both</c>, <c>check</c> (not said under strict mode) or
/// <c>strict</c> (said only under it). Re-record with <c>scripts/record-goldens.sh</c>.
/// </summary>
public sealed class GoldenFindingsTests
{
    private const string ErrorCases = "tests/Lispish.Tests/ErrorCases";
    private const string DuckErrorCases = "tests/Lispish.Duck.Tests/ErrorCases";

    private static readonly string Root = FindRoot();

    private static bool Recording => System.Environment.GetEnvironmentVariable("LISPISH_GOLDENS") == "record";

    [Theory]
    [InlineData("benchmarks", "benchmarks")]
    [InlineData("examples", "examples")]
    [InlineData("library", "src")]
    [InlineData("error-cases", ErrorCases)]
    [InlineData("duck-error-cases", DuckErrorCases)]
    public void Findings_are_as_recorded(string golden, string folder)
    {
        var path = Path.Combine(Root, "tests", "Lispish.LanguageServer.Tests", "Goldens", golden + ".txt");
        // A copy has no bin, obj or restored packages, which would change what is found from machine to machine.
        var copy = Directory.CreateTempSubdirectory("lispish-goldens-").FullName;
        try
        {
            var files = SourceFiles(Path.Combine(Root, folder));
            Assert.NotEmpty(files);
            foreach (var file in files)
            {
                var to = Path.Combine(copy, Path.GetRelativePath(Root, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }

            var names = files.Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal).ToList();
            var found = FindingsOf(copy, names);
            if (Recording)
            {
                File.WriteAllText(path, Text(names, found));
                return;
            }

            var expected = File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : "";
            var actual = Text(names, found);
            if (actual != expected)
            {
                // The editor gives a test in a type 100 ms, which a loaded machine can miss, so look once more.
                foreach (var name in Differing(expected, actual)) found[name] = Findings(copy, name);
                actual = Text(names, found);
            }

            if (actual != expected) Assert.Fail(Difference(golden, expected, actual));
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }

    private static string FindRoot()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (File.Exists(Path.Combine(at.FullName, "Lispish.slnx")))
                return at.FullName;
        throw new InvalidOperationException("Lispish.slnx was not found above " + AppContext.BaseDirectory);
    }

    private static List<string> SourceFiles(string folder) =>
    [
        .. Directory.EnumerateFiles(folder, "*.lsp"),
        .. Directory.EnumerateDirectories(folder)
            .Where(d => Path.GetFileName(d) is not ("bin" or "obj" or "node_modules"))
            .SelectMany(SourceFiles)
    ];

    private static ConcurrentDictionary<string, List<string>> FindingsOf(string copy, IReadOnlyList<string> names)
    {
        var found = new ConcurrentDictionary<string, List<string>>();
        var waiting = new ConcurrentQueue<string>(names);
        var failed = new ConcurrentQueue<Exception>();
        var workers = Enumerable.Range(0, Math.Min(4, System.Environment.ProcessorCount)).Select(_ => new Thread(() =>
        {
            try
            {
                while (failed.IsEmpty && waiting.TryDequeue(out var name)) found[name] = Findings(copy, name);
            }
            catch (Exception e)
            {
                failed.Enqueue(e);
            }
        }, maxStackSize: 16 * 1024 * 1024)).ToList();
        foreach (var worker in workers) worker.Start();
        foreach (var worker in workers) worker.Join();
        Assert.Empty(failed);
        return found;
    }

    private static List<string> Findings(string copy, string name)
    {
        var path = Path.Combine(copy, name);
        var plain = Findings(copy, path, strict: false);
        var strict = Findings(copy, path, strict: true);
        var unmatched = strict.ToList();
        var lines = plain.Select(f => (f.Start, Line: (unmatched.Remove(f) ? "both " : "check ") + f.Text)).ToList();
        lines.AddRange(unmatched.Select(f => (f.Start, Line: "strict " + f.Text)));
        return [.. lines.OrderBy(l => l.Start).ThenBy(l => l.Line, StringComparer.Ordinal).Select(l => l.Line)];
    }

    // One for each worker, as check has one for a whole project.
    [ThreadStatic] private static Evaluator? t_evaluator;

    private static List<(int Start, string Text)> Findings(string copy, string path, bool strict)
    {
        var server = Server.ForCheck(() => t_evaluator ??= new Evaluator());
        if (strict) server.AsStrict();
        server.Reach(path);
        var (text, findings) = server.Check(path);
        var index = new TextIndex(text);

        string At(int offset)
        {
            var (line, character) = index.PositionOf(offset);
            return $"{line + 1}:{character + 1}";
        }

        string OneLine(string said) => SortedChoices(said)
            .Replace(new Uri(copy).AbsoluteUri + "/", "")
            .Replace("/private" + copy + Path.DirectorySeparatorChar, "")
            .Replace(copy + Path.DirectorySeparatorChar, "")
            .ReplaceLineEndings("\\n");

        return
        [
            .. findings.Select(f => (f.Range.Start, OneLine(
                $"{At(f.Range.Start)}-{At(f.Range.End)} {Severity(f.Severity)} {f.Code ?? "parse"}: {f.Message}" +
                (f.Hint is { Length: > 0 } hint ? " | " + hint : ""))))
        ];
    }

    // Which order the choices of a union are in can differ from one run to the next, so they are sorted.
    private static string SortedChoices(string said)
    {
        var from = said.LastIndexOf("(or ", StringComparison.Ordinal);
        while (from >= 0)
        {
            var choices = new List<string>();
            var (depth, start, end) = (0, from + 4, from + 4);
            for (; end < said.Length && !(depth == 0 && said[end] == ')'); end++)
            {
                if (said[end] is '(' or '[' or '{') depth++;
                else if (said[end] is ')' or ']' or '}') depth--;
                else if (said[end] == ' ' && depth == 0)
                {
                    choices.Add(said[start..end]);
                    start = end + 1;
                }
            }

            if (end < said.Length)
            {
                choices.Add(said[start..end]);
                choices.Sort(StringComparer.Ordinal);
                said = said[..(from + 4)] + string.Join(' ', choices) + said[end..];
            }

            from = from == 0 ? -1 : said.LastIndexOf("(or ", from - 1, StringComparison.Ordinal);
        }

        return said;
    }

    private static string Severity(int severity) => severity switch
    {
        1 => "error",
        2 => "warning",
        3 => "information",
        _ => "hint"
    };

    private static string Text(IReadOnlyList<string> names, IReadOnlyDictionary<string, List<string>> found)
    {
        var text = new StringBuilder();
        foreach (var name in names.Where(n => found[n].Count > 0))
        {
            text.Append("== ").Append(name).Append('\n');
            foreach (var line in found[name]) text.Append(line).Append('\n');
        }

        return text.ToString();
    }

    private static Dictionary<string, string> Sections(string golden) =>
        golden.Split("== ", StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Split('\n', 2))
            .ToDictionary(s => s[0], s => s[^1]);

    private static List<string> Differing(string expected, string actual)
    {
        var (before, after) = (Sections(expected), Sections(actual));
        return [.. after.Keys.Union(before.Keys)
            .Where(n => before.GetValueOrDefault(n) != after.GetValueOrDefault(n) && File.Exists(Path.Combine(Root, n)))
            .Order(StringComparer.Ordinal)];
    }

    private static string Difference(string golden, string expected, string actual)
    {
        var (before, after) = (Sections(expected), Sections(actual));
        var changed = after.Keys.Union(before.Keys)
            .Where(n => before.GetValueOrDefault(n) != after.GetValueOrDefault(n))
            .Order(StringComparer.Ordinal).ToList();
        var shown = changed.Take(10).Select(n =>
            $"== {n}\nrecorded:\n{before.GetValueOrDefault(n)}found:\n{after.GetValueOrDefault(n)}");
        return $"Findings differ from Goldens/{golden}.txt in {changed.Count} file(s). If the change is meant, run " +
               "scripts/record-goldens.sh and read the diff.\n\n" + string.Join('\n', shown);
    }
}
