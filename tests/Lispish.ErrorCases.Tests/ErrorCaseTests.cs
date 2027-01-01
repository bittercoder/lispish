namespace Lispish.Tests;

/// <summary>
/// The golden files of errors: each program in ErrorCases is run and what it shows compared with its .txt, then judged
/// by <see cref="ErrorCriteria"/>. The rules that are known to be broken are listed in ErrorCases/allowed.txt, which
/// can only shrink. scripts/record-errors.sh re-records.
/// </summary>
// Runs alone: it listens to every exception, and what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public class ErrorCaseTests
{
    private const string How = "See .claude/skills/writing-errors. To record what is shown now: scripts/record-errors.sh";

    private static string AllowListPath => Path.Combine(ErrorCase.Folder, "allowed.txt");

    private static List<(string Case, string Rule, string Reason)> Allowed() =>
    [
        .. File.ReadAllLines(AllowListPath).Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split(": ", 3))
            .Select(p => (p[0], p.ElementAtOrDefault(1) ?? "", p.ElementAtOrDefault(2) ?? ""))
    ];

    // Unions and closed classes need .NET 11, so their cases are left out on .NET 10, which shows another error for them. The checks of
    // the allow lists, and recording, are only true of everything, so they are made on .NET 11 alone.
    public static TheoryData<string> Cases() => [.. ErrorCase.All().Select(c => c.Name)
#if !NET11_0_OR_GREATER
        .Where(n => !n.StartsWith("union-", StringComparison.Ordinal) && n != "class-closed-written" && n != "defunion-same-type-two-names")
#endif
    ];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Shows_what_is_recorded_and_keeps_to_the_rules(string name)
    {
        var @case = new ErrorCase(name);
        var result = ErrorCaseRunner.Run(@case);
        if (ErrorCaseRunner.Recording)
            File.WriteAllText(@case.Expected, result.Output.Length == 0 ? "" : result.Output + "\n");

        Assert.True(File.Exists(@case.Expected), $"{name} has no {name}.txt. {How}");
        // All of what was shown, since Assert.Equal cuts long strings short and a failure that comes and goes
        // can only be understood from what it showed the one time.
        var recorded = File.ReadAllText(@case.Expected).ReplaceLineEndings("\n").TrimEnd('\n');
        Assert.True(recorded == result.Output,
            $"{name}.txt records something else.\nShown:\n{result.Output}\nRecorded:\n{recorded}");

        var allowed = Allowed().Where(a => a.Case == name).Select(a => a.Rule).ToHashSet();
        var broken = result.Violations.Where(v => !allowed.Contains(v.Rule)).ToList();
        Assert.True(broken.Count == 0,
            $"{name} breaks rules of the writing-errors skill. Fix the error; do not list it.\n" +
            string.Join('\n', broken.Select(v => $"  {v.Rule}: {v.Found}")) + $"\n\n{result.Output}");
    }

    private static IEnumerable<(Diagnostic Of, Fix Fix)> FixesOf(string name) =>
        ErrorCaseRunner.Run(new ErrorCase(name)).Diagnostics.SelectMany(d => d.Fixes.Select(f => (d, f)));

    // Each fix is made in the case's own files and the program run again. A certain one has to leave no error, and a
    // likely one at least to be rid of this one. A suggestion may change what the program means, so it only has to read.
    [Theory]
    [MemberData(nameof(Cases))]
    public void Its_fixes_put_the_error_right(string name)
    {
        var @case = new ErrorCase(name);
        foreach (var (diagnostic, fix) in FixesOf(name).ToList())
        {
            var changed = fix.Edits
                .GroupBy(e => (SourceStore.Find(e.At) ?? diagnostic.Source)!)
                .ToDictionary(
                    g => Path.GetFileName(g.Key.Name ?? @case.Files[0]),
                    g => Fix.Apply(g.Key.Text, g));
            foreach (var text in changed.Values) Parser.ParseAll(text);
            if (fix.Confidence == Confidence.Suggestion) continue;

            var after = ErrorCaseRunner.Run(@case, changed).Output;
            // A program that waits for ever has also lost the error, after the two minutes that it is given.
            Assert.False(after.Contains(ErrorCaseRunner.Unfinished),
                $"The {fix.Confidence} fix \"{fix.Title}\" of {name} leaves a program that does not finish:\n{after}");
            var gone = fix.Confidence == Confidence.Certain ? "error: " : $"error: {diagnostic.Title}\n";
            Assert.False((after + "\n").Contains(gone),
                $"The {fix.Confidence} fix \"{fix.Title}\" of {name} left it wrong:\n{after}");
        }
    }

    // So that the test above is not passing for want of anything to apply.
    [Fact]
    public void Cases_offer_fixes_that_can_be_applied()
    {
        var sure = Cases().Select(row => (string)row.Data)
            .SelectMany(name => FixesOf(name).Where(f => f.Fix.Confidence != Confidence.Suggestion).Select(_ => name))
            .Distinct().ToList();

        Assert.True(sure.Count >= 8, $"Only {sure.Count} cases have a fix to apply: {string.Join(", ", sure)}");
    }

#if NET11_0_OR_GREATER
    [Fact]
    public void Every_allowed_rule_is_still_broken_and_has_a_reason()
    {
        var allowed = Allowed();
        var cases = ErrorCase.All().ToHashSet();
        var stale = allowed.Where(a => !cases.Contains(new ErrorCase(a.Case))
                || ErrorCaseRunner.Run(new ErrorCase(a.Case)).Violations.All(v => v.Rule != a.Rule))
            .ToList();

        // Recording only ever takes entries away. One is added by hand, with its reason.
        if (ErrorCaseRunner.Recording && stale.Count > 0)
        {
            var gone = stale.Select(a => $"{a.Case}: {a.Rule}: ").ToList();
            File.WriteAllLines(AllowListPath,
                File.ReadAllLines(AllowListPath).Where(l => !gone.Any(l.StartsWith)).ToList());
            return;
        }

        Assert.True(stale.Count == 0, "Fixed, or gone, but still in ErrorCases/allowed.txt (remove it): "
            + string.Join(", ", stale.Select(a => $"{a.Case}: {a.Rule}")));
        var unexplained = allowed.Where(a => a.Reason.Trim().Length < 10).Select(a => $"{a.Case}: {a.Rule}").ToList();
        Assert.True(unexplained.Count == 0, "Needs a reason in ErrorCases/allowed.txt: " + string.Join(", ", unexplained));
    }

#endif

    [Fact]
    public void Every_recorded_output_has_a_program()
    {
        var names = ErrorCase.All().Select(c => c.Name).ToHashSet();
        var orphans = Directory.GetFiles(ErrorCase.Folder, "*.txt").Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Where(n => n is not ("allowed" or "uncovered-raise-sites") && !names.Contains(n)).ToList();
        Assert.True(orphans.Count == 0, "No .lsp for: " + string.Join(", ", orphans));
    }
}
