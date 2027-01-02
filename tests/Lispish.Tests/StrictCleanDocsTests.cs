using System.Text.RegularExpressions;

namespace Lispish.Tests;

/// <summary>
/// Strict mode reports nothing in the code of the docs that the same code without it does not, so that what a reader
/// copies still checks. A block that shows what strict mode does not suit says so with
/// <c>(language :types :loose)</c> and why.
/// </summary>
public sealed class StrictCleanDocsTests
{
    // The blocks that are there to show a strict error, or cannot be checked here, by a text that each holds.
    private static readonly (string Page, string Holds)[] Reported =
    [
        ("agent-mistakes.md", "; error:"),
        ("strict-mode.md", "; error:"),
        ("strict-mode-values.md", "; error:"),
        ("strict-mode.md", "(strict-check)"),
        ("types-tutorial.md", "(:message (first (strict-check)))"),
        // Endpoints are forms of lispish-web, which is not loaded.
        ("web.md", "(defendpoints")
    ];

    public static TheoryData<string> Pages()
    {
        var data = new TheoryData<string>();
        foreach (var page in Directory.GetFiles(Site(), "*.md").Select(Path.GetFileName).Order(StringComparer.Ordinal))
            data.Add(page!);
        return data;
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void The_code_of_a_page_is_strict_clean(string page)
    {
        var problems = new List<string>();
        foreach (var (line, code) in Blocks(Lines(page)))
        {
            if (Reported.Any(r => r.Page == page && code.Any(l => l.Contains(r.Holds, StringComparison.Ordinal))))
                continue;
            if (!RuntimeHasUnionTypes && code.Any(l => NeedsUnionTypes.IsMatch(l))) continue;

            var strict = Look(code, "strict");
            if (strict.Count == 0) continue;
            var loose = Look(code, "loose");
            problems.AddRange(strict.Where(message => !loose.Remove(message))
                .Select(message => $"site/{page} line {line}: {message}"));
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    private static string[] Lines(string page) =>
        DocTokens.Fill(File.ReadAllText(Path.Combine(Site(), page))).ReplaceLineEndings("\n").Split('\n');

    // Each lisp fence, and each Lispish side of a compare fence, with the line of the page that it starts at.
    private static IEnumerable<(int Line, IReadOnlyList<string> Code)> Blocks(string[] lines)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            var open = lines[i].TrimStart();
            if (!open.StartsWith("```", StringComparison.Ordinal)) continue;
            var indent = lines[i].Length - open.Length;
            var fence = open[..^open.TrimStart('`').Length];
            var info = open[fence.Length..].Trim();
            var end = i + 1;
            while (end < lines.Length && !lines[end].TrimStart().StartsWith(fence, StringComparison.Ordinal)) end++;
            var body = lines[(i + 1)..end].Select(l => l.Length >= indent ? l[indent..] : l).ToList();
            var first = i + 2;
            i = end;

            if (info == "lisp" || info.StartsWith("lisp ", StringComparison.Ordinal)) yield return (first, body);
            if (!info.StartsWith("compare", StringComparison.Ordinal)) continue;
            var start = 0;
            for (var j = 0; j <= body.Count; j++)
            {
                if (j < body.Count && body[j].Trim() != "===") continue;
                var split = body.FindIndex(start, j - start, l => l.Trim() == "---");
                if (split >= 0) yield return (first + split + 1, body[(split + 1)..j]);
                start = j + 1;
            }
        }
    }

    // A block is checked alone, as it is run alone.
    private static List<string> Look(IReadOnlyList<string> code, string mode)
    {
        var source = code.ToList();
        if (!source.Any(l => l.StartsWith("(language ", StringComparison.Ordinal)))
            source.Insert(source.FindIndex(l => l.StartsWith("(module ", StringComparison.Ordinal)) + 1,
                $"(language :types :{mode})");
        using var folder = new ScriptFolder();
        var file = Path.Combine(folder.Path, "block.lsp");
        File.WriteAllLines(file, source);
        return Check.Look(file, TextWriter.Null).Messages.Select(m => m.Message).ToList();
    }

    private static readonly Regex NeedsUnionTypes = new(@"\(defunion\s+\S+\s+[^\s(]|\(:closed\)");

    private static readonly bool RuntimeHasUnionTypes =
        typeof(object).Assembly.GetType("System.Runtime.CompilerServices.UnionAttribute") is not null;

    private static string Site()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Lispish.slnx"))) folder = folder.Parent!;
        return Path.Combine(folder.FullName, "site");
    }
}
