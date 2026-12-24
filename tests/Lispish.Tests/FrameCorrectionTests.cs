namespace Lispish.Tests;

/// <summary>The corrected code that a frame error offers, in the recorded cases, runs.</summary>
public class FrameCorrectionTests
{
    public static TheoryData<string> Cases() =>
        [.. ErrorCase.All().Select(c => c.Name).Where(n => n.StartsWith("frames-", StringComparison.Ordinal))];

    // Code that an error says to write runs, after what the case's program defines.
    [Theory]
    [MemberData(nameof(Cases))]
    public void ItsCorrectedCodeRuns(string name)
    {
        var lines = File.ReadAllLines(new ErrorCase(name).Expected);
        var said = "";
        foreach (var line in lines)
        {
            // A sentence that ends with a colon comes before code, except where it says what something takes.
            if (line.StartsWith("    (", StringComparison.Ordinal) && said.EndsWith(':') && !said.Contains(" takes "))
            {
                using var evaluator = new Evaluator();
                var defined = File.ReadLines(Path.Combine(ErrorCase.Folder, name + ".lsp"))
                    .Where(l => l.StartsWith("(require", StringComparison.Ordinal) || l.StartsWith("(define (", StringComparison.Ordinal)
                        || l.StartsWith("(define t ", StringComparison.Ordinal) || l.StartsWith("(define s ", StringComparison.Ordinal));
                evaluator.EvalAll(string.Join('\n', defined) + "\n" + line.Trim());
            }

            if (line.Length > 0) said = line;
        }
    }
}
