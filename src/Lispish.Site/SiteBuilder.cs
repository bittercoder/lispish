using System.Net;
using System.Text;

namespace Lispish.Site;

/// <summary>
/// Builds the site from a folder of Markdown pages, whose nav.txt names each of them, a line each, in the order of the
/// navigation. A line in square brackets starts a chapter.
/// </summary>
public static class SiteBuilder
{
    // Says that a folder was made by a build, and so may be emptied by the next.
    private const string Marker = ".lispish-site";

    // Embedded files that are written as they are.
    private static readonly string[] Assets = ["theme.js", "search.js", "favicon.svg", "logo.svg", "logo-dark.svg",
        "vendor/mermaid/mermaid.min.js", "vendor/mermaid/LICENSE", "vendor/mermaid/README.txt"];

    public static IReadOnlyList<Page> Load(
        string source, Func<string, IReadOnlyList<Lispish.Playground.PlaygroundOutput>?>? run = null)
    {
        var listed = new List<string>();
        var topBar = new HashSet<string>();
        var chapters = new List<string>();
        var chapter = "";
        foreach (var line in File.ReadAllLines(Path.Combine(source, "nav.txt")).Select(line => line.Trim()))
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) chapter = line[1..^1];
            else
            {
                // A page that starts with @ is linked from the top bar, and is in no chapter.
                var inTopBar = line.StartsWith('@');
                var path = inTopBar ? line[1..].Trim() : line;
                listed.Add(path);
                chapters.Add(inTopBar ? "" : chapter);
                if (inTopBar) topBar.Add(path);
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

        // A folder of pages with no reference.txt has no reference.
        var pages = listed
            .Select((path, i) =>
                Page.Parse(path, File.ReadAllText(Path.Combine(source, path)), run) with { Chapter = chapters[i], InTopBar = topBar.Contains(path) })
            .ToList();

        // The reference links to the pages, so it is made from them.
        var layout = Path.Combine(source, "reference.txt");
        var reference = File.Exists(layout)
            ? ReferenceBuilder.Pages(File.ReadAllText(layout), new Lispish.Evaluator().Reference(), pages, run)
            : [];
        present.UnionWith(reference.Select(page => page.Path));

        pages.AddRange(reference);

        foreach (var page in pages)
        {
            if (page.Links.FirstOrDefault(link => !present.Contains(link)) is { } broken)
                throw new SiteException($"{page.Path} links to {broken}, which there is no page for");
        }

        return pages;
    }

    /// <param name="runtime">The published wwwroot of Lispish.Wasm, or null to write the pages alone.</param>
    /// <param name="run">Runs an example for what it showed, so that its page holds that; or null to leave them unrun.</param>
    public static void Build(string source, string output, string? runtime = null,
        Func<string, IReadOnlyList<Lispish.Playground.PlaygroundOutput>?>? run = null)
    {
        var pages = Load(source, run);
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

        // docs.js imports search.js, so it is asked for by the same version as the pages ask for it.
        using (var docs = new StreamReader(Resource("docs.js")))
            File.WriteAllText(Path.Combine(output, "docs.js"), version.Length == 0 ? docs.ReadToEnd() : Versioned(docs.ReadToEnd(), version));

        File.WriteAllText(Path.Combine(output, "search-index.json"), SearchIndex(pages));

        foreach (var asset in Assets)
        {
            using var from = Resource(asset);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(output, asset))!);
            using var to = File.Create(Path.Combine(output, asset));
            from.CopyTo(to);
        }

        foreach (var page in pages)
        {
            var path = Path.Combine(output, page.HtmlPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Html(page, pages, version));
        }
    }

    /// <summary>What the search box looks through: the pages, and the headings of each with their text and code.</summary>
    public static string SearchIndex(IReadOnlyList<Page> pages) => System.Text.Json.JsonSerializer.Serialize(
        new
        {
            pages = pages.Select(page => new { url = page.HtmlPath, title = page.Title, chapter = page.Chapter }),
            entries = pages.SelectMany((page, i) => page.Entries.Select(entry => new
            {
                page = i, id = entry.Id, heading = entry.Heading, text = entry.Text, code = entry.Code
            }))
        },
        new System.Text.Json.JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

    private static Stream Resource(string name) => typeof(SiteBuilder).Assembly.GetManifestResourceStream(name)!;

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
        var sequence = pages.Where(other => !other.InTopBar).ToList();
        foreach (var chapter in sequence.GroupBy(other => other.Chapter))
        {
            if (chapter.Key.Length > 0) navigation.Append($"<p class=\"chapter\">{Encode(chapter.Key)}</p>\n");
            navigation.Append("<ul>\n");
            foreach (var other in chapter)
                navigation.Append($"<li><a href=\"{root}{other.HtmlPath}\"{Current(other.Path)}>{Encode(other.Title)}</a></li>\n");
            navigation.Append("</ul>\n");
        }

        string Current(string path) => path == page.Path ? " aria-current=\"page\"" : "";

        var footer = "";
        var at = sequence.TakeWhile(other => other != page).Count();
        if (at < sequence.Count)
        {
            var back = at == 0 ? "" : Step("back", "prev", sequence[at - 1], "← Previous");
            var next = at + 1 == sequence.Count ? "" : Step("next", "next", sequence[at + 1], "Next →");
            footer = $"<footer class=\"pager\">\n{back}{next}</footer>\n";
        }

        string Step(string name, string rel, Page to, string label) =>
            $"<a class=\"{name}\" rel=\"{rel}\" href=\"{root}{to.HtmlPath}\"><small>{label}</small>{Encode(to.Title)}</a>\n";

        var styles = new StringBuilder();
        var script = new StringBuilder();
        var examples = page.Examples.Count > 0;
        if (examples || page.HasRepl)
            styles.Append($"<link rel=\"stylesheet\" href=\"{root}lispish-example.css{stamp}\">\n");
        if (page.HasRepl) styles.Append($"<link rel=\"stylesheet\" href=\"{root}lispish-repl.css{stamp}\">\n");
        if (examples) script.Append(Mount("mountExamples", "lispish-example.js"));
        if (page.HasRepl) script.Append(Mount("mountRepls", "lispish-repl.js"));

        var home = pages[0].HtmlPath;
        var topLinks = string.Concat(pages.Where(other => other.InTopBar).Select(other =>
            $"<a class=\"toplink\" href=\"{root}{other.HtmlPath}\"{Current(other.Path)}>{Encode(other.Title)}</a>\n"));

        var toc = "";
        if (page.Sections.Count > 0)
        {
            var links = string.Concat(page.Sections.Select(
                section => $"<a href=\"#{section.Id}\">{Encode(section.Title)}</a>\n"));
            toc = $"<aside class=\"toc\" aria-label=\"On this page\">\n<h4>On this page</h4>\n{links}</aside>\n";
        }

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
            <header class="top">
            <button type="button" class="iconbtn needs-script" id="navtoggle" aria-label="Show or hide the navigation" aria-controls="side" aria-expanded="true">{Icons.Menu}</button>
            <a class="logo" href="{root}{home}"><img class="logo-light" src="{root}logo.svg" width="95" height="30" alt="Lispish"><img class="logo-dark" src="{root}logo-dark.svg" width="95" height="30" alt="Lispish"></a>
            <span class="grow"></span>
            <div class="searchbox needs-script" role="search">{Icons.Search}<input id="search" type="search" placeholder="Search the docs…" autocomplete="off" spellcheck="false" aria-label="Search the docs" role="combobox" aria-expanded="false" aria-controls="results" aria-autocomplete="list"><kbd>/</kbd><div id="results" role="listbox" aria-label="Search results" hidden></div></div>
            <span class="grow"></span>
            <button type="button" class="iconbtn needs-script" id="theme">{Icons.Moon}{Icons.Sun}</button>
            {topLinks}</header>
            <script>{ShowThemeMode}</script>
            <div class="shell">
            <nav class="side" id="side" aria-label="Pages">
            {navigation}</nav>
            <script>{PlaceNavigation}</script>
            <main class="main">
            <article class="article">
            {page.Body}{footer}</article>
            </main>
            {toc}</div>
            <div id="scrim"></div>
            {Mount("mountThemeToggle", "theme.js", "document.getElementById('theme')")}{Mount("mountDocs", "docs.js", $"{{ root: '{root}', index: '{root}search-index.json{stamp}' }}")}{script}</body>
            </html>

            """;
    }

    // Run before the page is painted. theme.js and docs.js, which change what is remembered, come later. On a narrow
    // screen the navigation starts out of the way, as it is a drawer there.
    private const string ApplyTheme =
        "try{const t=localStorage.getItem('lispish-theme');" +
        "if(t==='light'||t==='dark')document.documentElement.dataset.theme=t}catch{}" +
        "{let n='open';try{n=localStorage.getItem('lispish-nav')==='closed'?'closed':'open'}catch{}" +
        "document.documentElement.dataset.nav=matchMedia('(max-width:52em)').matches?'closed':n}";

    // Run as soon as the navigation is there, before it is painted. It is scrolled to where it was left, and then, if the
    // current page's link is out of sight, so that the link is in the middle. While the navigation is closed it has no
    // width, so nothing is measured or remembered until it is opened.
    private const string PlaceNavigation =
        "{const side=document.getElementById('side'),key='lispish-nav-scroll';" +
        "const place=()=>{if(!side.clientWidth)return;" +
        "try{side.scrollTop=+sessionStorage.getItem(key)||0}catch{}" +
        "const link=side.querySelector('[aria-current]');if(!link)return;" +
        "const a=link.getBoundingClientRect(),b=side.getBoundingClientRect();" +
        "if(a.top<b.top||a.bottom>b.bottom)side.scrollTop+=(a.top+a.bottom-b.top-b.bottom)/2};" +
        "place();let shown=side.clientWidth>0;" +
        "new ResizeObserver(()=>{const now=side.clientWidth>0;if(now&&!shown)place();shown=now}).observe(side);" +
        "addEventListener('pagehide',()=>{if(side.clientWidth)try{sessionStorage.setItem(key,side.scrollTop)}catch{}});" +
        "addEventListener('pageshow',event=>{if(event.persisted)place()})}";

    // The theme button's icon shows the theme that is in use, from the start. theme.js, which comes later, keeps it so.
    private const string ShowThemeMode =
        "document.getElementById('theme').dataset.mode=document.documentElement.dataset.theme??" +
        "(matchMedia('(prefers-color-scheme: dark)').matches?'dark':'light')";

    private static class Icons
    {
        private const string Open = "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"";
        public const string Menu = Open + "><path d=\"M4 7h16M4 12h16M4 17h16\"/></svg>";
        public const string Search = Open + "><circle cx=\"11\" cy=\"11\" r=\"7\"/><path d=\"m20 20-3.5-3.5\"/></svg>";
        public const string Moon = Open + " class=\"moon\"><path d=\"M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z\"/></svg>";
        public const string Sun = Open + " class=\"sun\"><circle cx=\"12\" cy=\"12\" r=\"4\"/><path d=\"M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4\"/></svg>";
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
