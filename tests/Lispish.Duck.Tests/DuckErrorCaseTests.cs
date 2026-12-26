using System.Runtime.CompilerServices;

namespace Lispish.Tests;

internal static class OwnCases
{
    [ModuleInitializer]
    public static void Use() => ErrorCase.Folder = Path.Combine(Path.GetDirectoryName(Here())!, "ErrorCases");

    private static string Here([CallerFilePath] string here = "") => here;
}

/// <summary>
/// The golden files of the errors that need DuckDB loaded, kept and judged as those of Lispish.Tests are (see
/// ErrorCaseTests). scripts/record-errors.sh re-records.
/// </summary>
// Runs alone: it listens to every exception.
[TestClass(DisableParallelization = true)]
public class DuckErrorCaseTests
{
    // Skipped on CI for now; they run everywhere else.
    public DuckErrorCaseTests() => Assert.SkipWhen(System.Environment.GetEnvironmentVariable("CI") == "true", "DuckDB tests are flaky on CI");

    // Sites that no program can reach: they need a machine or a package that is broken.
    private static readonly string[] Unreachable =
    [
        "DuckDB.NET 2.0 or later",        // needs DuckDB.NET 1 to be loaded
        "native library could not be loaded", // needs a platform that DuckDB has no library for
        "throw unsupported(name, kind)",  // a type that the schema was checked for before the rows are read
        "throw new IOException",          // needs a disk that fills as DuckDB writes
    ];

    public static TheoryData<string> Cases() => [.. ErrorCase.All().Select(c => c.Name)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Shows_what_is_recorded_and_keeps_to_the_rules(string name)
    {
        var @case = new ErrorCase(name);
        var result = ErrorCaseRunner.Run(@case);
        if (ErrorCaseRunner.Recording) File.WriteAllText(@case.Expected, result.Output + "\n");

        // All of what was shown, since Assert.Equal cuts long strings short and a failure that comes and goes
        // can only be understood from what it showed the one time.
        var recorded = File.ReadAllText(@case.Expected).ReplaceLineEndings("\n").TrimEnd('\n');
        Assert.True(recorded == result.Output,
            $"{name}.txt records something else.\nShown:\n{result.Output}\nRecorded:\n{recorded}");
        Assert.True(result.Violations.Count == 0,
            $"{name} breaks rules of the writing-errors skill:\n" +
            string.Join('\n', result.Violations.Select(v => $"  {v.Rule}: {v.Found}")) + $"\n\n{result.Output}");
    }

#if NET11_0_OR_GREATER
    [Fact(Skip = RaiseSites.NeedsExactLines,
        SkipUnless = nameof(RaiseSites.LinesAreExact), SkipType = typeof(RaiseSites))]
    public void Every_raise_site_that_needs_DuckDB_is_reached_by_a_case()
    {
        var hits = ErrorCase.All().SelectMany(c => ErrorCaseRunner.Run(c).Hits).Distinct().ToList();
        var missing = RaiseSites.OfDuckOnly()
            .Where(site => !hits.Any(site.IsReachedBy) && !Unreachable.Any(site.Key.Contains))
            .Select(s => s.Key).ToList();

        Assert.True(missing.Count == 0, "Add a case to tests/Lispish.Duck.Tests/ErrorCases that raises:\n  "
                                        + string.Join("\n  ", missing));
    }
#endif
}
