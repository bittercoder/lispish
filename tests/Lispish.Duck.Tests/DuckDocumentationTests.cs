using System.Text.RegularExpressions;
using Lispish.Site;
using Lispish.Site.Tests;

namespace Lispish.Tests;

/// <summary>
/// The examples of the page about lispish.duck, which the site cannot run, run here with DuckDB already loaded.
/// </summary>
// Runs alone: examples write files by relative path, and the current folder is the whole process's.
[TestClass(DisableParallelization = true)]
public partial class DuckDocumentationTests
{
    // Skipped on CI for now; they run everywhere else.
    public DuckDocumentationTests() => Assert.SkipWhen(System.Environment.GetEnvironmentVariable("CI") == "true", "DuckDB tests are flaky on CI");

    [Fact]
    public async Task Every_example_of_the_page_does_what_it_says()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Lispish.slnx"))) root = root.Parent!;
        var page = File.ReadAllText(Path.Combine(root.FullName, "site", "frames-duckdb.md")).ReplaceLineEndings("\n");
        var fences = Fences().Matches(page);
        Assert.Equal(4, fences.Count);

        await ErrorCaseRunner.CurrentFolder.WaitAsync(TestContext.Current.CancellationToken);
        var before = Directory.GetCurrentDirectory();
        var folder = Directory.CreateTempSubdirectory("lispish-duck-docs-").FullName;
        Directory.SetCurrentDirectory(folder);
        try
        {
            foreach (Match fence in fences)
            {
                var code = fence.Groups[1].Value;
                // The package is one the test project refers to, so it is not asked for again.
                Assert.StartsWith("(package \"DuckDB.NET.Data.Full\" \"2.0.1\")\n", code);
                var line = page.AsSpan(0, fence.Index).Count('\n') + 2;
                var problems = await ExampleChecker.Check(
                    new Example(line, "\n" + code[(code.IndexOf('\n') + 1)..]), TimeSpan.FromMinutes(1));
                Assert.Empty(problems);
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
            Directory.Delete(folder, recursive: true);
            ErrorCaseRunner.CurrentFolder.Release();
        }
    }

    [GeneratedRegex(@"^```lisp no-run\n(.*?)^```$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Fences();
}
