using System.Net;
using System.Text;

namespace Lispish.Site;

/// <summary>
/// Builds the site from a folder of Markdown pages, whose nav.txt names each of them, a line each, in the order of the
/// navigation.
/// </summary>
public static class SiteBuilder
{
    // Says that a folder was made by a build, and so may be emptied by the next.
    private const string Marker = ".lispish-site";

    public static IReadOnlyList<Page> Load(string source)
    {
        var listed = File.ReadAllLines(Path.Combine(source, "nav.txt"))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToList();
        var present = Directory.EnumerateFiles(source, "*.md", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(source, file).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        if (listed.GroupBy(path => path).FirstOrDefault(group => group.Count() > 1) is { } twice)
            throw new SiteException($"nav.txt lists {twice.Key} more than once");
        if (listed.FirstOrDefault(path => !present.Contains(path)) is { } missing)
            throw new SiteException($"nav.txt lists {missing}, which there is no page for");
        if (present.Except(listed).Order().FirstOrDefault() is { } unlisted)
            throw new SiteException($"{unlisted} is not listed in nav.txt");

        var pages = listed
            .Select(path => Page.Parse(path, File.ReadAllText(Path.Combine(source, path))))
            .ToList();

        foreach (var page in pages)
        {
            if (page.Links.FirstOrDefault(link => !present.Contains(link)) is { } broken)
                throw new SiteException($"{page.Path} links to {broken}, which there is no page for");
        }

        return pages;
    }

    /// <param name="runtime">The published wwwroot of Lispish.Wasm, or null to write the pages alone.</param>
    public static void Build(string source, string output, string? runtime = null)
    {
        var pages = Load(source);
        Empty(output);

        if (runtime is not null) CopyRuntime(runtime, output);

        using (var style = typeof(SiteBuilder).Assembly.GetManifestResourceStream("site.css")!)
        using (var file = File.Create(Path.Combine(output, "site.css")))
            style.CopyTo(file);

        foreach (var page in pages)
        {
            var path = Path.Combine(output, page.HtmlPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Html(page, pages));
        }
    }

    private static void Empty(string output)
    {
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
        {
            if (!File.Exists(Path.Combine(output, Marker)))
                throw new SiteException($"{output} has files in it that a build did not make, so it is left alone");
            Directory.Delete(output, recursive: true);
        }

        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, Marker), "");
    }

    // All but the page for trying examples on, and the compressed copies, which GitHub Pages does not use.
    private static void CopyRuntime(string runtime, string output)
    {
        foreach (var file in Directory.EnumerateFiles(runtime, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(runtime, file);
            if (relative == "example.html" || Path.GetExtension(file) is ".br" or ".gz") continue;

            var path = Path.Combine(output, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path);
        }
    }

    private static string Html(Page page, IReadOnlyList<Page> pages)
    {
        // The way from the page to the top of the site, so that every address can be relative.
        var root = string.Concat(Enumerable.Repeat("../", page.Path.Count(c => c == '/')));

        var navigation = new StringBuilder();
        foreach (var other in pages)
        {
            var current = other == page ? " aria-current=\"page\"" : "";
            navigation.Append($"<li><a href=\"{root}{other.HtmlPath}\"{current}>{Encode(other.Title)}</a></li>\n");
        }

        var styles = new StringBuilder();
        var script = new StringBuilder();
        var examples = page.Examples.Count > 0;
        if (examples || page.HasRepl)
            styles.Append($"<link rel=\"stylesheet\" href=\"{root}lispish-example.css\">\n");
        if (page.HasRepl) styles.Append($"<link rel=\"stylesheet\" href=\"{root}lispish-repl.css\">\n");
        if (examples) script.Append(Mount("mountExamples", "lispish-example.js"));
        if (page.HasRepl) script.Append(Mount("mountRepls", "lispish-repl.js"));

        // A module's address has to start with ./ or ../, or the browser does not take it to be an address.
        string Mount(string function, string file) =>
            $"<script type=\"module\">\nimport {{ {function} }} from '{(root.Length == 0 ? "./" : root)}{file}';\n" +
            $"{function}();\n</script>\n";

        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{Encode(page.Title)} - Lispish</title>
            <link rel="stylesheet" href="{root}site.css">
            {styles}</head>
            <body>
            <nav>
            <ul>
            {navigation}</ul>
            </nav>
            <main>
            {page.Body}</main>
            {script}</body>
            </html>

            """;
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
