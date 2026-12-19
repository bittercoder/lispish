using System.Net;
using System.Text;

namespace Lispish.Site;

/// <summary>
/// Builds the site from a folder of Markdown pages, whose nav.txt names each of them, a line each, in the order of the
/// navigation. A line in square brackets starts a chapter. To these are added a page of contents, and one with all of
/// them on it.
/// </summary>
public static class SiteBuilder
{
    // Says that a folder was made by a build, and so may be emptied by the next.
    private const string Marker = ".lispish-site";

    private const string Contents = "contents.md";
    private const string All = "all.md";

    // Embedded files that are written as they are.
    private static readonly string[] Assets = ["theme.js", "favicon.svg", "logo.svg", "logo-dark.svg"];

    public static IReadOnlyList<Page> Load(string source)
    {
        var listed = new List<string>();
        var chapters = new List<string>();
        var chapter = "";
        foreach (var line in File.ReadAllLines(Path.Combine(source, "nav.txt")).Select(line => line.Trim()))
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) chapter = line[1..^1];
            else
            {
                listed.Add(line);
                chapters.Add(chapter);
            }
        }

        var present = Directory.EnumerateFiles(source, "*.md", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(source, file).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        if (listed.GroupBy(path => path).FirstOrDefault(group => group.Count() > 1) is { } twice)
            throw new SiteException($"nav.txt lists {twice.Key} more than once");
        if (listed.FirstOrDefault(path => !present.Contains(path)) is { } missing)
            throw new SiteException($"nav.txt lists {missing}, which there is no page for");
        if (present.Except(listed).Order().FirstOrDefault() is { } unlisted)
            throw new SiteException($"{unlisted} is not listed in nav.txt");
        if (listed.FirstOrDefault(path => path is Contents or All) is { } taken)
            throw new SiteException($"{taken} is the name of a page that the build makes");

        var pages = listed
            .Select((path, i) =>
                Page.Parse(path, File.ReadAllText(Path.Combine(source, path))) with { Chapter = chapters[i] })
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

        var version = runtime is null ? "" : CopyRuntime(runtime, output);

        using (var file = File.Create(Path.Combine(output, "site.css")))
        {
            foreach (var style in new[] { "palette.css", "site.css" })
            {
                using var part = Resource(style);
                part.CopyTo(file);
            }
        }

        foreach (var asset in Assets)
        {
            using var from = Resource(asset);
            using var to = File.Create(Path.Combine(output, asset));
            from.CopyTo(to);
        }

        foreach (var page in pages.Append(ContentsPage(pages)).Append(OnePage(source, pages)))
        {
            var path = Path.Combine(output, page.HtmlPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Html(page, pages, version));
        }
    }

    private static Stream Resource(string name) => typeof(SiteBuilder).Assembly.GetManifestResourceStream(name)!;

    private static Page ContentsPage(IReadOnlyList<Page> pages)
    {
        var body = new StringBuilder("<h1>Contents</h1>\n");
        body.Append($"<p><a href=\"{Path.ChangeExtension(All, ".html")}\">Everything on one page</a></p>\n");
        foreach (var chapter in pages.GroupBy(page => page.Chapter))
        {
            if (chapter.Key.Length > 0) body.Append($"<h2>{Encode(chapter.Key)}</h2>\n");
            body.Append("<ul class=\"contents\">\n");
            foreach (var page in chapter)
            {
                body.Append($"<li><a href=\"{page.HtmlPath}\">{Encode(page.Title)}</a>");
                if (page.Sections.Count > 0)
                {
                    body.Append("\n<ul>\n");
                    foreach (var section in page.Sections)
                        body.Append($"<li><a href=\"{page.HtmlPath}#{section.Id}\">{Encode(section.Title)}</a></li>\n");
                    body.Append("</ul>");
                }

                body.Append("</li>\n");
            }

            body.Append("</ul>\n");
        }

        return new Page(Contents, "Contents", body.ToString(), [], []);
    }

    // The REPL is left out, being a thing to use rather than to read.
    private static Page OnePage(string source, IReadOnlyList<Page> pages)
    {
        var included = pages.Where(page => !page.HasRepl).Select(page => page.Path).ToHashSet(StringComparer.Ordinal);
        var body = new StringBuilder("<h1>Everything on one page</h1>\n");
        var examples = new List<Example>();
        foreach (var path in pages.Select(page => page.Path).Where(included.Contains))
        {
            var part = Page.Parse(path, File.ReadAllText(Path.Combine(source, path)), included);
            body.Append($"<section>\n{part.Body}</section>\n");
            examples.AddRange(part.Examples);
        }

        return new Page(All, "Everything on one page", body.ToString(), examples, []);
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

    // All but the compressed copies, which GitHub Pages does not use. Returns a version of the runtime.
    //
    // GitHub Pages lets a browser keep a file for hours, and dotnet.js, which names the files it loads, has no hash in its
    // name, so after a deploy a browser could run the runtime it had kept. A file that is asked for by a version, which
    // is a hash of the whole runtime, is not mistaken for another deploy's. The files that import one another say so.
    private static string CopyRuntime(string runtime, string output)
    {
        var files = Directory.EnumerateFiles(runtime, "*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is not (".br" or ".gz"))
            .Order(StringComparer.Ordinal)
            .ToList();

        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var file in files)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(runtime, file).Replace('\\', '/')));
            hash.AppendData(File.ReadAllBytes(file));
        }

        var version = Convert.ToHexStringLower(hash.GetHashAndReset())[..12];

        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(runtime, file);
            var path = Path.Combine(output, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (Path.GetExtension(file) == ".js" && Path.GetDirectoryName(relative) == "")
                File.WriteAllText(path, Versioned(File.ReadAllText(file), version));
            else
                File.Copy(file, path);
        }

        return version;
    }

    // Every address of a script that is in quotes, as './name.js' or './_framework/name.js', is given the version.
    private static string Versioned(string script, string version) =>
        System.Text.RegularExpressions.Regex.Replace(
            script, @"(['""])(\./[\w./-]+\.js)\1", $"$1$2?v={version}$1");

    private static string Html(Page page, IReadOnlyList<Page> pages, string version)
    {
        var stamp = version.Length == 0 ? "" : $"?v={version}";
        // The way from the page to the top of the site, so that every address can be relative.
        var root = string.Concat(Enumerable.Repeat("../", page.Path.Count(c => c == '/')));

        var navigation = new StringBuilder();
        foreach (var chapter in pages.GroupBy(other => other.Chapter))
        {
            if (chapter.Key.Length > 0) navigation.Append($"<p class=\"chapter\">{Encode(chapter.Key)}</p>\n");
            navigation.Append("<ul>\n");
            foreach (var other in chapter)
                navigation.Append($"<li><a href=\"{root}{other.HtmlPath}\"{Current(other.Path)}>{Encode(other.Title)}</a></li>\n");
            navigation.Append("</ul>\n");
        }

        string Current(string path) => path == page.Path ? " aria-current=\"page\"" : "";

        var footer = "";
        var at = pages.TakeWhile(other => other != page).Count();
        if (at < pages.Count)
        {
            var back = at == 0 ? "" : Step("back", "prev", pages[at - 1], "Back: ");
            var next = at + 1 == pages.Count ? "" : Step("next", "next", pages[at + 1], "Next: ");
            footer = $"<footer class=\"pager\">\n{back}<a class=\"up\" href=\"{root}contents.html\">Contents</a>\n{next}</footer>\n";
        }

        string Step(string name, string rel, Page to, string label) =>
            $"<a class=\"{name}\" rel=\"{rel}\" href=\"{root}{to.HtmlPath}\">{label}{Encode(to.Title)}</a>\n";

        var styles = new StringBuilder();
        var script = new StringBuilder();
        var examples = page.Examples.Count > 0;
        if (examples || page.HasRepl)
            styles.Append($"<link rel=\"stylesheet\" href=\"{root}lispish-example.css{stamp}\">\n");
        if (page.HasRepl) styles.Append($"<link rel=\"stylesheet\" href=\"{root}lispish-repl.css{stamp}\">\n");
        if (examples) script.Append(Mount("mountExamples", "lispish-example.js"));
        if (page.HasRepl) script.Append(Mount("mountRepls", "lispish-repl.js"));

        var home = pages[0].HtmlPath;

        // A module's address has to start with ./ or ../, or the browser does not take it to be an address.
        string Mount(string function, string file, string argument = "") =>
            $"<script type=\"module\">\nimport {{ {function} }} from '{(root.Length == 0 ? "./" : root)}{file}{stamp}';\n" +
            $"{function}({argument});\n</script>\n";

        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{Encode(page.Title)} - Lispish</title>
            <script>{ApplyTheme}</script>
            <link rel="icon" href="{root}favicon.svg" type="image/svg+xml">
            <link rel="stylesheet" href="{root}site.css{stamp}">
            {styles}</head>
            <body>
            <header>
            <a class="logo" href="{root}{home}"><img class="logo-light" src="{root}logo.svg" alt="Lispish"><img class="logo-dark" src="{root}logo-dark.svg" alt="Lispish"></a>
            <a href="{root}contents.html"{Current(Contents)}>Contents</a>
            <a href="{root}all.html"{Current(All)}>One page</a>
            <button type="button" id="theme" hidden></button>
            </header>
            <div class="layout">
            <nav aria-label="Pages">
            {navigation}</nav>
            <main>
            {page.Body}{footer}</main>
            </div>
            {Mount("mountThemeToggle", "theme.js", "document.getElementById('theme')")}{script}</body>
            </html>

            """;
    }

    // Run before the page is painted. theme.js, which changes what is remembered, comes later.
    private const string ApplyTheme =
        "try{const t=localStorage.getItem('lispish-theme');" +
        "if(t==='light'||t==='dark')document.documentElement.dataset.theme=t}catch{}";

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
