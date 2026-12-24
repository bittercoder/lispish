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

    // Unions need .NET 11, so their cases are left out on .NET 10, which shows another error for them. The checks of
    // the allow lists, and recording, are only true of everything, so they are made on .NET 11 alone.
    public static TheoryData<string> Cases() => [.. ErrorCase.All().Select(c => c.Name)
#if !NET11_0_OR_GREATER
        .Where(n => !n.StartsWith("union-", StringComparison.Ordinal))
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
        Assert.Equal(File.ReadAllText(@case.Expected).ReplaceLineEndings("\n").TrimEnd('\n'), result.Output);

        var allowed = Allowed().Where(a => a.Case == name).Select(a => a.Rule).ToHashSet();
        var broken = result.Violations.Where(v => !allowed.Contains(v.Rule)).ToList();
        Assert.True(broken.Count == 0,
            $"{name} breaks rules of the writing-errors skill. Fix the error; do not list it.\n" +
            string.Join('\n', broken.Select(v => $"  {v.Rule}: {v.Found}")) + $"\n\n{result.Output}");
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
