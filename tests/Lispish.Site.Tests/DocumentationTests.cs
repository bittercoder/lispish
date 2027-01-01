namespace Lispish.Site.Tests;

/// <summary>Every example that the site can run does what its page says. See <see cref="ExampleChecker"/>.</summary>
public sealed class DocumentationTests : IDisposable
{
    private static readonly string Pages = FindPages();

    // Examples write files by relative path, as they can in the browser's memory, so each is run in a folder of its own.
    // No other test class may rely on the current folder, as it is the whole process's.
    private readonly string _before = Directory.GetCurrentDirectory();
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-example").FullName;

    public DocumentationTests() => Directory.SetCurrentDirectory(_folder);

    public void Dispose()
    {
        Directory.SetCurrentDirectory(_before);
        Directory.Delete(_folder, recursive: true);
    }

    public static TheoryData<string, int> Examples()
    {
        var data = new TheoryData<string, int>();
        foreach (var page in SiteBuilder.Load(Pages))
        foreach (var example in page.Examples.Concat(page.Compared))
            data.Add(page.Path, example.Line);
        return data;
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public async Task TheExample_DoesWhatThePageSays(string path, int line)
    {
        var page = Page.Parse(path, DocTokens.Fill(File.ReadAllText(Path.Combine(Pages, path))));
        var example = page.Examples.Concat(page.Compared).Single(e => e.Line == line);
        Assert.SkipWhen(NeedsUnionTypes(example.Source) && !RuntimeHasUnionTypes, "unions of .NET types need .NET 11");

        var problems = await ExampleChecker.Check(example, TimeSpan.FromSeconds(30));

        Assert.True(problems.Count == 0, string.Join('\n', problems.Select(problem => $"site/{path} {problem}")));
    }

    private static readonly bool RuntimeHasUnionTypes =
        typeof(object).Assembly.GetType("System.Runtime.CompilerServices.UnionAttribute") is not null;

    // A defunion of types, such as (defunion Name long string), which has no case written as a list, or a closed class.
    private static bool NeedsUnionTypes(string source) =>
        System.Text.RegularExpressions.Regex.IsMatch(source, @"\(defunion\s+\S+\s+[^\s(]|\(:closed\)");

    private static string FindPages()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Lispish.slnx"))) folder = folder.Parent!;
        return Path.Combine(folder.FullName, "site");
    }
}
