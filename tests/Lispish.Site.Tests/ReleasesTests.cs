using Lispish.Site;

namespace Lispish.Site.Tests;

public sealed class ReleasesTests : IDisposable
{
    private readonly string _repository = Directory.CreateTempSubdirectory("releases-").FullName;

    public void Dispose() => Directory.Delete(_repository, recursive: true);

    private Page Releases(string changelog)
    {
        var site = Directory.CreateDirectory(Path.Combine(_repository, "site")).FullName;
        File.WriteAllText(Path.Combine(_repository, "CHANGELOG.md"), changelog);
        File.WriteAllText(Path.Combine(site, "nav.txt"), "releases.md\nloops.md");
        File.WriteAllText(Path.Combine(site, "releases.md"), "# Releases\n\n<!-- releases -->\n");
        File.WriteAllText(Path.Combine(site, "loops.md"), "# Loops\n");
        return SiteBuilder.Load(site)[0];
    }

    [Fact]
    public void A_version_that_is_not_released_is_called_the_next_release()
    {
        File.WriteAllText(Path.Combine(_repository, "nav.txt"), "loops.md");
        File.WriteAllText(Path.Combine(_repository, "loops.md"), "# Loops\n\nNew in {{next}}.\n");

        Assert.Contains("New in the next release.", SiteBuilder.Load(_repository)[0].Body);
    }

    [Theory]
    [InlineData("0.8.0", "0.8.0 and 0.8")]
    [InlineData("1.2.3", "1.2.3 and 1.2")]
    // A prerelease's project asks for all of it, and its images have no other tag.
    [InlineData("0.9.0-rc.1", "0.9.0-rc.1 and 0.9.0-rc.1")]
    public void A_token_is_filled_with_the_version_being_built(string version, string filled) =>
        Assert.Equal(filled, DocTokens.Fill("{{version}} and {{series}}", version));

    [Fact]
    public void A_page_has_the_version_of_the_build()
    {
        File.WriteAllText(Path.Combine(_repository, "nav.txt"), "loops.md");
        File.WriteAllText(Path.Combine(_repository, "loops.md"), "# Loops\n\nAsk for {{series}}.\n");

        var body = SiteBuilder.Load(_repository)[0].Body;

        Assert.Contains(DocTokens.Fill("Ask for {{series}}."), body);
        Assert.DoesNotContain("{{", body);
    }

    [Fact]
    public void Each_version_of_the_changelog_is_a_card()
    {
        var page = Releases("# Changelog\n\n## 0.2.0 - 2026-02-03\n\n### Added\n\n- Loops.\n\n## 0.1.0 - 2026-01-02\n\n- First.\n");

        Assert.Equal(["0.2.0", "0.1.0"], page.Sections.Select(section => section.Title));
        Assert.Equal(2, page.Body.Split("<section class=\"release\">").Length - 1);
        Assert.Contains("<em>3 February 2026</em>", page.Body);
        Assert.Contains("releases/tag/v0.2.0", page.Body);
        Assert.Contains("<li>Loops.</li>", page.Body);
    }

    [Theory]
    [InlineData("https://lispish.bittercoder.net/loops.html")]
    [InlineData("https://bittercoder.github.io/lispish/loops.html")]
    public void A_link_to_the_published_site_stays_in_the_copy_being_read(string url)
    {
        var page = Releases($"## 0.1.0 - 2026-01-02\n\nSee [loops]({url}#for).\n");

        Assert.Contains("href=\"loops.html#for\"", page.Body);
    }

    [Theory]
    [InlineData("0.2.0")]
    [InlineData("Unreleased")]
    [InlineData("0.2.0 - 2026-13-01")]
    public void A_heading_without_a_version_and_date_is_refused(string heading)
    {
        var error = Assert.Throws<SiteException>(() => Releases($"## {heading}\n\n- Loops.\n"));

        Assert.Equal($"CHANGELOG.md: write '## {heading}' as '## 1.2.3 - 2026-01-31'", error.Message);
    }
}
