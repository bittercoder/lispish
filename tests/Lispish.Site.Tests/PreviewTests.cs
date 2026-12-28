using Lispish.Site;

namespace Lispish.Site.Tests;

public sealed class PreviewTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("preview-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Func<string, string> Build(bool preview)
    {
        string In(string name) => Directory.CreateDirectory(Path.Combine(_folder, name)).FullName;
        var (source, released, output) = (In("source"), In("released"), In("output"));
        File.WriteAllText(Path.Combine(source, "nav.txt"), "index.md\nloops.md\nnew.md");
        foreach (var name in new[] { "index", "loops", "new" })
            File.WriteAllText(Path.Combine(source, name + ".md"), $"# {name}\n");
        File.WriteAllText(Path.Combine(released, "loops.html"), "");

        SiteBuilder.Build(source, output, released: preview ? released : null);
        return page => File.ReadAllText(Path.Combine(output, page));
    }

    [Fact]
    public void A_preview_links_to_the_released_page_or_to_the_released_home()
    {
        var page = Build(preview: true);

        Assert.Contains("<a href=\"../loops.html\">Read the released docs</a>", page("loops.html"));
        Assert.Contains("<a href=\"../index.html\">Read the released docs</a>", page("new.html"));
        Assert.Contains("<meta name=\"robots\" content=\"noindex\">", page("new.html"));
    }

    [Fact]
    public void The_released_site_is_not_marked_as_a_preview()
    {
        var page = Build(preview: false);

        Assert.DoesNotContain("noindex", page("loops.html"));
        Assert.DoesNotContain("class=\"preview\"", page("loops.html"));
    }
}
