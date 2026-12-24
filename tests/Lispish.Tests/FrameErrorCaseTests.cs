using System.Runtime.CompilerServices;
using Lispish;

namespace Lispish.Tests;

/// <summary>
/// What every error of lispish.frames and show-frame looks like. Each case in FrameErrorCases is a program (name.lsp) and
/// what it shows (name.txt). Set UPDATE_ERRORS=1 to write the .txt files afresh, and read what changed.
/// </summary>
[TestClass(DisableParallelization = true)]
public class FrameErrorCaseTests
{
    public static TheoryData<string> Cases => new(Directory.GetFiles(Folder(), "*.lsp")
        .Select(p => Path.GetFileNameWithoutExtension(p)!).Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(Cases))]
    public void ShowsWhatIsWrong(string name)
    {
        var source = File.ReadAllText(Path.Combine(Folder(), name + ".lsp"));
        var shown = FrameErrors.Of(source).Shown.TrimEnd() + "\n";

        var expected = Path.Combine(Folder(), name + ".txt");
        if (System.Environment.GetEnvironmentVariable("UPDATE_ERRORS") == "1") File.WriteAllText(expected, shown);
        Assert.Equal(File.ReadAllText(expected).ReplaceLineEndings("\n"), shown);
    }

    // Code that an error says to write runs, after what the case's program defines.
    [Theory]
    [MemberData(nameof(Cases))]
    public void ItsCorrectedCodeRuns(string name)
    {
        var lines = File.ReadAllLines(Path.Combine(Folder(), name + ".txt"));
        var said = "";
        foreach (var line in lines)
        {
            // A sentence that ends with a colon comes before code, except where it says what something takes.
            if (line.StartsWith("    (", StringComparison.Ordinal) && said.EndsWith(':') && !said.Contains(" takes "))
            {
                using var evaluator = new Evaluator();
                var defined = File.ReadLines(Path.Combine(Folder(), name + ".lsp"))
                    .Where(l => l.StartsWith("(require", StringComparison.Ordinal) || l.StartsWith("(define (", StringComparison.Ordinal)
                        || l.StartsWith("(define t ", StringComparison.Ordinal) || l.StartsWith("(define s ", StringComparison.Ordinal));
                evaluator.EvalAll(string.Join('\n', defined) + "\n" + line.Trim());
            }

            if (line.Length > 0) said = line;
        }
    }

    private static string Folder([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "FrameErrorCases");
}
