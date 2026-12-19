using System.Text.RegularExpressions;

namespace Lispish.Site.Tests;

/// <summary>index.md lists every page, for those who read the Markdown rather than the site.</summary>
public sealed class ContentsTests
{
    [Fact]
    public void TheHomePage_ListsEveryPageOfTheNavigation_InItsOrder()
    {
        var pages = File.ReadAllLines(Path.Combine(Site, "nav.txt"))
            .Select(line => line.TrimStart('@'))
            .Where(line => line.EndsWith(".md", StringComparison.Ordinal) && line != "index.md");

        var index = File.ReadAllText(Path.Combine(Site, "index.md"));
        var section = index.Split("\n## All pages\n").ElementAtOrDefault(1) ?? "";
        var listed = Regex.Matches(section, @"^- \[[^\]]+\]\(([^)]+\.md)\)", RegexOptions.Multiline)
            .Select(match => match.Groups[1].Value);

        Assert.Equal(pages, listed);
    }

    private static string Site
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder.FullName, "Lispish.slnx"))) folder = folder.Parent!;
            return Path.Combine(folder.FullName, "site");
        }
    }
}
