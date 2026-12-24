using System.Text.Json;
using System.Xml.Linq;

namespace Lispish.Tests;

/// <summary>How the test projects themselves are set up.</summary>
public class TestProjectTests
{
    // xunit reads DisableParallelization only where the parallel mode is "all", which it learns from
    // xunit.runner.json beside the built tests. Anywhere else a test that says it runs alone does not, and one that
    // changes the current folder breaks whichever test is running beside it.
    [Fact]
    public void A_project_with_tests_that_run_alone_gives_xunit_the_mode_that_lets_them()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Lispish.slnx"))) root = root.Parent!;

        var ignored = new DirectoryInfo(Path.Combine(root.FullName, "tests")).GetDirectories()
            .Where(project => Sources(project).Any(f => File.ReadAllText(f.FullName).Contains("(DisableParallelization = true)")))
            .Where(project => !IsAll(project) || !IsCopied(project))
            .Select(project => project.Name)
            .ToList();

        Assert.Empty(ignored);
    }

    private static IEnumerable<FileInfo> Sources(DirectoryInfo project) =>
        project.GetFiles("*.cs")
            .Concat(project.GetDirectories().Where(d => d.Name is not ("bin" or "obj"))
                .SelectMany(d => d.GetFiles("*.cs", SearchOption.AllDirectories)));

    private static bool IsAll(DirectoryInfo project)
    {
        var file = Path.Combine(project.FullName, "xunit.runner.json");
        if (!File.Exists(file)) return false;
        using var json = JsonDocument.Parse(File.ReadAllText(file));
        return json.RootElement.TryGetProperty("parallelMode", out var mode) && mode.GetString() == "all";
    }

    private static bool IsCopied(DirectoryInfo project) =>
        project.GetFiles("*.csproj").Any(f => XDocument.Load(f.FullName).Descendants("Content")
            .Any(c => (string?)c.Attribute("Include") == "xunit.runner.json"
                      && c.Attribute("CopyToOutputDirectory") is not null));
}
