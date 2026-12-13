using System.Text.RegularExpressions;

namespace Lispish.Site.Tests;

/// <summary>Every link within the site leads to a page that is built, and to an anchor that it has.</summary>
public sealed partial class LinkTests : IDisposable
{
    private readonly string _output = Path.Combine(Directory.CreateTempSubdirectory("lispish-links").FullName, "out");

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_output)!, recursive: true);

    [GeneratedRegex("<a [^>]*?href=\"([^\"]*)\"")]
    private static partial Regex Links();

    [GeneratedRegex(" id=\"([^\"]*)\"")]
    private static partial Regex Ids();

    [Fact]
    public void TheSite_HasNoBrokenLinksOrAnchors()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Lispish.slnx"))) folder = folder.Parent!;
        SiteBuilder.Build(Path.Combine(folder.FullName, "site"), _output);

        var pages = Directory.GetFiles(_output, "*.html", SearchOption.AllDirectories)
            .ToDictionary(path => new Uri(path).AbsolutePath, File.ReadAllText);
        var ids = pages.ToDictionary(page => page.Key,
            page => Ids().Matches(page.Value).Select(m => m.Groups[1].Value).ToList());
        var broken = new List<string>();
        foreach (var (path, html) in pages)
        {
            if (ids[path].Count != ids[path].Distinct().Count()) broken.Add($"{path} has an id twice");
            foreach (var url in Links().Matches(html).Select(m => m.Groups[1].Value))
            {
                var target = new Uri(new Uri("file://" + path), url);
                if (!target.IsFile) continue;
                var fragment = Uri.UnescapeDataString(target.Fragment.TrimStart('#'));
                if (!ids.TryGetValue(target.AbsolutePath, out var there) || fragment != "" && !there.Contains(fragment))
                    broken.Add($"{Path.GetFileName(path)}: {url}");
            }
        }

        Assert.Empty(broken);
    }
}
