using System.Runtime.CompilerServices;
using Lispish;

namespace Lispish.Tests;

/// <summary>
/// Every function and macro should say what it does. The names that still do not are listed in undocumented.txt,
/// which can only shrink: a name that is undocumented and not listed fails, and so does one that has a doc and is
/// still listed. Set LISPISH_UPDATE_ALLOWLIST=1 to rewrite the file from what is found.
/// </summary>
public class DocRatchetTests
{
    private static string AllowListPath([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "undocumented.txt");

    private static List<string> Undocumented()
    {
        using var evaluator = new Evaluator();
        var names = ((StringValue)evaluator.Eval(Parser.ParseAll("(join \" \" (map (lambda (n) (str (lispish-name-name n))) (names :function :macro)))").First())).Value.Split(' ');
        return
        [
            .. names
                .Where(name => evaluator.DocOf(name) is null)
                .Distinct()
                .Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public void TheUndocumentedNames_AreExactlyThoseOnTheAllowList()
    {
        var found = Undocumented();
        if (System.Environment.GetEnvironmentVariable("LISPISH_UPDATE_ALLOWLIST") == "1")
            File.WriteAllLines(AllowListPath(), found);
        var listed = File.Exists(AllowListPath())
            ? File.ReadAllLines(AllowListPath()).Where(l => l.Length > 0).ToList()
            : [];

        var missing = found.Except(listed).ToList();
        var stale = listed.Except(found).ToList();
        Assert.True(missing.Count == 0, "No doc, and not on undocumented.txt (write one, don't list it): " + string.Join(" ", missing));
        Assert.True(stale.Count == 0, "Has a doc, or is gone, but is still on undocumented.txt (remove it): " + string.Join(" ", stale));
    }
}
