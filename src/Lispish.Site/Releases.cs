using System.Globalization;
using System.Text.RegularExpressions;

namespace Lispish.Site;

// The page that has the marker is filled with CHANGELOG.md, which is beside the folder of pages.
internal static partial class Releases
{
    public const string Marker = "<!-- releases -->";

    public static string Fill(string markdown, string repository)
    {
        var file = Path.Combine(repository, "CHANGELOG.md");
        if (!File.Exists(file)) throw new SiteException($"The releases page is made from {file}, which there is none of");

        var changelog = File.ReadAllText(file).ReplaceLineEndings("\n");
        var cards = ("\n" + changelog).Split("\n## ").Skip(1).Select(Card);
        return markdown.Replace(Marker, string.Join('\n', cards));
    }

    // The blank lines let what is inside the HTML be read as Markdown.
    private static string Card(string release)
    {
        var end = release.IndexOf('\n');
        var heading = end < 0 ? release : release[..end];
        var match = Heading().Match(heading);
        if (!match.Success || !DateOnly.TryParseExact(
                match.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new SiteException($"CHANGELOG.md: write '## {heading}' as '## 1.2.3 - 2026-01-31'");

        var version = match.Groups["version"].Value;
        var notes = end < 0 ? "" : release[end..].Trim();
        // A link to the published site is made relative, so that it is checked, and stays in the copy being read.
        notes = PublishedLink().Replace(notes, "$1.md");
        return $"""
            <section class="release">

            ## {version}

            *{date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}* · [GitHub release](https://github.com/bittercoder/lispish/releases/tag/v{version}) · [NuGet](https://www.nuget.org/packages/lispish/{version})

            {notes}

            </section>

            """;
    }

    [GeneratedRegex(@"^(?<version>\d+\.\d+\.\d+) - (?<date>\S+)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"https://(?:lispish\.bittercoder\.net|bittercoder\.github\.io/lispish)/([\w-]+)\.html")]
    private static partial Regex PublishedLink();
}
