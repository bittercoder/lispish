namespace Lispish.Site.Tests;

/// <summary>Every example that the site can run does what its page says. See <see cref="ExampleChecker"/>.</summary>
public class DocumentationTests
{
    private static readonly string Pages = FindPages();

    public static TheoryData<string, int> Examples()
    {
        var data = new TheoryData<string, int>();
        foreach (var page in SiteBuilder.Load(Pages))
        foreach (var example in page.Examples)
            data.Add(page.Path, example.Line);
        return data;
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public async Task TheExample_DoesWhatThePageSays(string path, int line)
    {
        var page = Page.Parse(path, File.ReadAllText(Path.Combine(Pages, path)));
        var example = page.Examples.Single(e => e.Line == line);

        var problems = await ExampleChecker.Check(example, TimeSpan.FromSeconds(30));

        Assert.True(problems.Count == 0, string.Join('\n', problems.Select(problem => $"site/{path} {problem}")));
    }

    private static string FindPages()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Lispish.slnx"))) folder = folder.Parent!;
        return Path.Combine(folder.FullName, "site");
    }
}
