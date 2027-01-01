namespace Lispish.Tests;

public sealed class StrictCleanDocsTests
{
    [Fact]
    public void Dump()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Lispish.slnx"))) root = root.Parent!;
        var site = Path.Combine(root.FullName, "site");
        var output = new System.Text.StringBuilder();
        int total = 0, bad = 0;
        foreach (var page in Directory.GetFiles(site, "*.md").Order(StringComparer.Ordinal))
        {
            var lines = File.ReadAllLines(page);
            for (var i = 0; i < lines.Length; i++)
            {
                var open = lines[i].TrimStart();
                if (!open.StartsWith("```")) continue;
                var indent = lines[i].Length - open.Length;
                var ticks = open.Length - open.TrimStart('`').Length;
                var info = open[ticks..].Trim();
                var end = i + 1;
                while (end < lines.Length && !lines[end].TrimStart().StartsWith(new string('`', ticks))) end++;
                var body = lines[(i + 1)..end].Select(l => l.Length >= indent ? l[indent..] : l).ToList();
                var at = i + 2;
                i = end;
                var blocks = new List<(int, List<string>, string)>();
                if (info == "lisp" || info.StartsWith("lisp ")) blocks.Add((at, body, info));
                else if (info.StartsWith("compare"))
                {
                    var start = 0;
                    for (var j = 0; j <= body.Count; j++)
                        if (j == body.Count || body[j].Trim() == "===")
                        {
                            var split = body.FindIndex(start, j - start, l => l.Trim() == "---");
                            if (split >= 0) blocks.Add((at + split + 1, body[(split + 1)..j], "compare"));
                            start = j + 1;
                        }
                }
                foreach (var (line, code, kind) in blocks)
                {
                    total++;
                    using var folder = new ScriptFolder();
                    string[] Look(string mode, out string text)
                    {
                        var source = code.ToList();
                        var module = source.FindIndex(l => l.StartsWith("(module ", StringComparison.Ordinal));
                        if (!source.Any(l => l.StartsWith("(language ", StringComparison.Ordinal)))
                            source.Insert(module + 1, $"(language :types :{mode})");
                        var file = Path.Combine(folder.Path, "a.lsp");
                        File.WriteAllLines(file, source);
                        var errors = new StringWriter();
                        var messages = Check.Look(file, errors).Messages.Select(m => m.Message).ToArray();
                        text = errors.ToString().Replace(folder.Path, "");
                        return messages;
                    }

                    var loose = Look("loose", out _).ToList();
                    var found = Look("strict", out var shown).Where(m => !loose.Remove(m)).ToArray();
                    if (found.Length == 0) continue;
                    bad++;
                    output.AppendLine($"=== {Path.GetFileName(page)}:{line} [{kind}] n={found.Length} err={code.Any(l => l.Contains(";error>") || l.Contains("; error"))}");
                    output.AppendLine(shown); output.AppendLine("STRICTONLY " + string.Join(" ## ", found));
                }
            }
        }
        output.AppendLine($"TOTAL {bad} of {total}");
        File.WriteAllText(System.Environment.GetEnvironmentVariable("DUMP")!, output.ToString());
    }
}
