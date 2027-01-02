using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Lispish.Site;

/// <summary>
/// Builds the site from a folder of Markdown pages, whose nav.txt names each of them, a line each, in the order of the
/// navigation. A line in square brackets starts a chapter, and a line such as {data: Data} starts a section of chapters,
/// with the name of its icon and its title.
/// </summary>
public static partial class SiteBuilder
{
    // Says that a folder was made by a build, and so may be emptied by the next.
    private const string Marker = ".lispish-site";

    // Embedded files that are written as they are.
    private static readonly string[] Assets = ["theme.js", "search.js", "carousel.js", "favicon.svg",
        "vendor/mermaid/mermaid.min.js", "vendor/mermaid/LICENSE", "vendor/mermaid/README.txt"];

    public static IReadOnlyList<Page> Load(
        string source, Func<string, IReadOnlyList<Lispish.Playground.PlaygroundOutput>?>? run = null)
    {
        var listed = new List<Listed>();
        var area = (Icon: "", Title: "");
        var chapter = "";
        var number = 0;
        foreach (var line in File.ReadAllLines(Path.Combine(source, "nav.txt")).Select(line => line.Trim()))
        {
            number++;
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) chapter = line[1..^1];
            else
            {
                var braces = Braces().Match(line);
                if (!braces.Success && (line.Contains('{') || line.Contains('}')))
                    throw new SiteException(
                        $"nav.txt:{number}: '{line}' needs the form {{icon: Title}}, alone for a section or after a page");
                var icon = braces.Groups["icon"].Value;
                if (braces.Success && !NavIcons.Has(icon)) throw UnknownIcon($"nav.txt:{number}", icon);
                var title = braces.Groups["title"].Value.Trim();
                var path = braces.Success ? braces.Groups["path"].Value.Trim() : line;

                if (path.Length == 0)
                {
                    area = (icon, title);
                    chapter = "";
                }
                // A page that starts with @ is linked from the top bar, and is in no chapter.
                else if (path.StartsWith('@'))
                    listed.Add(new Listed(path[1..].Trim()) { InTopBar = true });
                else
                    listed.Add(new Listed(path)
                    {
                        Area = area.Title,
                        Chapter = chapter,
                        Icon = braces.Success ? icon : area.Icon,
                        Label = braces.Success ? title : null
                    });
            }
        }

        var present = Directory.EnumerateFiles(source, "*.md", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(source, file).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        var paths = listed.Select(entry => entry.Path).ToList();
        if (paths.GroupBy(path => path).FirstOrDefault(group => group.Count() > 1) is { } twice)
            throw new SiteException($"nav.txt lists {twice.Key} more than once");
        if (paths.FirstOrDefault(path => !present.Contains(path)) is { } missing)
            throw new SiteException($"nav.txt lists {missing}, which there is no page for");
        if (present.Except(paths).Order().FirstOrDefault() is { } unlisted)
            throw new SiteException($"{unlisted} is not listed in nav.txt");

        // A folder of pages with no reference.txt has no reference.
        var pages = listed
            .Select(entry => Page.Parse(entry.Path, Read(source, entry.Path), run) with
            {
                Area = entry.Area, Chapter = entry.Chapter, Icon = entry.Icon, Label = entry.Label, InTopBar = entry.InTopBar
            })
            .ToList();

        // The reference links to the pages, so it is made from them.
        var layout = Path.Combine(source, "reference.txt");
        var reference = File.Exists(layout)
            ? ReferenceBuilder.Pages(File.ReadAllText(layout), new Lispish.Evaluator().Reference(), pages, run)
            : [];
        present.UnionWith(reference.Select(page => page.Path));

        // The reference is a section of its own, after the others.
        pages.AddRange(reference.Select(page => page with { Area = "Reference", Icon = "ref" }));

        foreach (var page in pages)
        {
            if (page.Links.FirstOrDefault(link => !present.Contains(link)) is { } broken)
                throw new SiteException($"{page.Path} links to {broken}, which there is no page for");
        }

        return pages.Select(page => Filled(page, pages)).ToList();
    }

    private static string Read(string source, string path)
    {
        // Before the changelog goes in, which is shown as it is written.
        var markdown = DocTokens.Fill(File.ReadAllText(Path.Combine(source, path)));
        return markdown.Contains(Releases.Marker) ? Releases.Fill(markdown, Path.GetDirectoryName(Path.GetFullPath(source))!) : markdown;
    }

    private sealed record Listed(string Path)
    {
        public string Area { get; init; } = "";
        public string Chapter { get; init; } = "";
        public string Icon { get; init; } = "";
        public string? Label { get; init; }
        public bool InTopBar { get; init; }
    }

    [GeneratedRegex(@"^(?<path>[^{}]*)\{(?<icon>\w+):(?<title>[^{}]+)\}$")]
    private static partial Regex Braces();

    // A page asks for a section's icon with <i data-icon="name"></i>, for how many pages it has with data-count, and for
    // the large logo with data-logo="hero".
    [GeneratedRegex("<i data-(?<what>icon|count|logo)=\"(?<name>[^\"]*)\"></i>")]
    private static partial Regex Placeholder();

    private static SiteException UnknownIcon(string where, string name) => new(
        $"{where}: there is no icon named '{name}'. The icons are {string.Join(", ", NavIcons.Names)}");

    private static Page Filled(Page page, IReadOnlyList<Page> pages)
    {
        if (!Placeholder().IsMatch(page.Body)) return page;
        return page with
        {
            Body = Placeholder().Replace(page.Body, match =>
            {
                var name = match.Groups["name"].Value;
                if (match.Groups["what"].Value == "logo")
                    return name == "hero"
                        ? Logo.Svg(hero: true)
                        : throw new SiteException($"{page.Path}: there is no logo named '{name}'. Write data-logo=\"hero\"");
                if (!NavIcons.Has(name)) throw UnknownIcon(page.Path, name);
                if (match.Groups["what"].Value == "icon") return NavIcons.Svg(name);
                var count = pages.Count(other => other.Area.Length > 0 && other.Icon == name);
                if (count == 0)
                    throw new SiteException($"{page.Path}: no section of nav.txt has the icon '{name}', so it has no pages to count");
                return $"<span class=\"count\">{count} {(count == 1 ? "page" : "pages")}</span>";
            })
        };
    }

    /// <param name="runtime">The published wwwroot of Lispish.Wasm, or null to write the pages alone.</param>
    /// <param name="run">Runs an example for what it showed, so that its page holds that; or null to leave them unrun.</param>
    /// <param name="released">
    /// For a preview of what is not released, the folder of the released site. Each page then says that it is a preview,
    /// and links to the released page, which the preview is published in a folder under; or null.
    /// </param>
    /// <param name="examples">The folder of the Playground's examples, which goes with a runtime; or null.</param>
    public static void Build(string source, string output, string? runtime = null,
        Func<string, IReadOnlyList<Lispish.Playground.PlaygroundOutput>?>? run = null, string? released = null,
        string? examples = null)
    {
        var pages = Load(source, run);
        var library = examples is null ? null : PlaygroundExamples.Module(PlaygroundExamples.Load(examples));
        Empty(output);

        var version = runtime is null ? "" : CopyRuntime(runtime, output, library);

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
            var counterpart = released is null ? null
                : File.Exists(Path.Combine(released, page.HtmlPath)) ? page.HtmlPath : pages[0].HtmlPath;
            File.WriteAllText(path, Html(page, pages, version, counterpart));
            File.WriteAllText(Path.Combine(output, page.Path), DocPages.Plain(page.Source));
        }

        File.WriteAllText(Path.Combine(output, "llms.txt"), LlmsIndex(pages));
        var layout = Path.Combine(source, "reference.txt");
        if (File.Exists(layout))
            File.WriteAllText(Path.Combine(output, "reference", "names.txt"),
                ReferenceBuilder.NameList(File.ReadAllText(layout), new Lispish.Evaluator().Reference()));
    }

    /// <summary>What the search box looks through: the pages, and the headings of each with their text and code.</summary>
    public static string SearchIndex(IReadOnlyList<Page> pages) => System.Text.Json.JsonSerializer.Serialize(
        new
        {
            pages = pages.Select(page => new { url = page.HtmlPath, title = page.Title, area = page.Area, chapter = page.Chapter }),
            entries = pages.SelectMany((page, i) => page.Entries.Select(entry => new
            {
                page = i, id = entry.Id, heading = entry.Heading, text = entry.Text, code = entry.Code
            }))
        },
        new System.Text.Json.JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

    /// <summary>What an agent reads first: how to look things up, and every page with its first sentence.</summary>
    public static string LlmsIndex(IReadOnlyList<Page> pages)
    {
        var text = new StringBuilder("""
            # Lispish

            > A Lisp on .NET, with Clojure-style syntax and strict types by default. Code that works in Clojure, Common Lisp or
            > C# often does not work here, so read the primer before writing any.

            - Writing Lispish? Read [the primer](agents.md), then [common mistakes](agent-mistakes.md).
            - Looking up a name? Search [names.txt](reference/names.txt), a line for each one.
            - With Lispish installed, `lispish doc <name>` and `lispish doc --search <words>` match the installed version.
            - Each page below is Markdown. The same address ending in .html is for people.

            """);
        var heading = "";
        foreach (var page in pages.Where(p => p.Path != "index.md"))
        {
            var under = page.Area.Length == 0 ? "Start here"
                : page.Chapter.Length == 0 ? page.Area : $"{page.Area}: {page.Chapter}";
            if (under != heading) text.Append($"\n## {under}\n\n");
            heading = under;
            var about = FirstSentence(page.Entries.FirstOrDefault()?.Text ?? "");
            text.Append($"- [{page.Title}]({page.Path}){(about.Length > 0 ? ": " + about : "")}\n");
        }

        return text.ToString();
    }

    // A full stop that ends a sentence is followed by a space and a capital.
    private static string FirstSentence(string text)
    {
        var end = Regex.Match(text, @"[.!?](?=\s+[A-Z`(]|$)");
        var sentence = end.Success ? text[..(end.Index + 1)] : text;
        return sentence.Length <= 160 ? sentence : sentence[..sentence.LastIndexOf(' ', 157)] + "...";
    }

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
    private static string CopyRuntime(string runtime, string output, string? library)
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

        // So that a change to the examples alone is a new version.
        if (library is not null)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(library));
            File.WriteAllText(Path.Combine(output, "playground-library.js"), library);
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
        Regex.Replace(
            script, @"(['""])(\./[\w./-]+\.js)\1", $"$1$2?v={version}$1");

    private static string Html(Page page, IReadOnlyList<Page> pages, string version, string? released)
    {
        var stamp = version.Length == 0 ? "" : $"?v={version}";
        // The way from the page to the top of the site, so that every address can be relative.
        var root = string.Concat(Enumerable.Repeat("../", page.Path.Count(c => c == '/')));

        var sequence = pages.Where(other => !other.InTopBar).ToList();
        var navigation = Navigation(page, sequence, root);

        // Previous and next stay in the section that is being read, which the documentation's home page leads into.
        var footer = "";
        var at = sequence.IndexOf(page);
        if (at >= 0)
        {
            bool Leaves(Page to) => page.Area.Length > 0 && to.Area != page.Area;
            var before = at == 0 ? null : sequence[at - 1];
            if (before is not null && Leaves(before)) before = sequence.FirstOrDefault(other => other.HasCards);
            var after = at + 1 == sequence.Count ? null : sequence[at + 1];
            if (after is not null && Leaves(after)) after = null;

            var back = before is null ? "" : Step("back", "prev", before, "← Previous");
            var next = after is null ? "" : Step("next", "next", after, "Next →");
            footer = $"<footer class=\"pager\">\n{back}{next}</footer>\n";
        }

        string Step(string name, string rel, Page to, string label) =>
            $"<a class=\"{name}\" rel=\"{rel}\" href=\"{root}{to.HtmlPath}\"><small>{label}</small>{Encode(to.Area.Length == 0 ? to.Label ?? to.Title : to.Title)}</a>\n";

        var styles = new StringBuilder();
        var script = new StringBuilder();
        var examples = page.Examples.Count > 0;
        if (examples || page.HasPlayground)
            styles.Append($"<link rel=\"stylesheet\" href=\"{root}lispish-example.css{stamp}\">\n");
        if (page.HasPlayground)
        {
            foreach (var sheet in (string[])["lispish-repl.css", "lispish-playground.css"])
                styles.Append($"<link rel=\"stylesheet\" href=\"{root}{sheet}{stamp}\">\n");
        }
        if (examples) script.Append(Mount("mountExamples", "lispish-example.js"));
        if (page.HasPlayground)
            script.Append(Mount("mountPlaygrounds", "lispish-playground.js", onError: PlaygroundFailed));
        if (page.Body.Contains("class=\"carousel\""))
            script.Append(Mount("mountCarousel", "carousel.js", "document.querySelector('.carousel')"));

        var (unlisted, banner) = released is null
            ? ("", "")
            : ("<meta name=\"robots\" content=\"noindex\">\n",
                "<p class=\"preview\">This page is a preview, and describes changes that aren't released. " +
                $"<a href=\"{root}../{released}\">Read the released docs</a>.</p>\n");

        var home = pages[0].HtmlPath;
        var topLinks = string.Concat(pages.Where(other => other.InTopBar).Select(other =>
            $"<a class=\"toplink\" href=\"{root}{other.HtmlPath}\"{Current(other, page)}>{Encode(other.Title)}</a>\n"));

        var toc = "";
        // The cards of the documentation's home page are its contents, so it has no list of them beside it.
        if (page.Sections.Count > 0 && !page.HasCards)
        {
            var links = string.Concat(page.Sections.Select(
                section => $"<a href=\"#{section.Id}\">{Encode(section.Title)}</a>\n"));
            toc = $"<aside class=\"toc\" aria-label=\"On this page\">\n<h4>On this page</h4>\n{links}</aside>\n";
        }

        // A module's address has to start with ./ or ../, or the browser does not take it to be an address.
        string Mount(string function, string file, string argument = "", string onError = "") =>
            $"<script type=\"module\"{(onError.Length == 0 ? "" : $" onerror=\"{onError}\"")}>\nimport {{ {function} }} from '{(root.Length == 0 ? "./" : root)}{file}{stamp}';\n" +
            $"{function}({argument});\n</script>\n";

        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{Encode(page.Title)} - Lispish</title>
            {unlisted}            <script>{ApplyTheme}</script>
            <link rel="icon" href="{root}favicon.svg" type="image/svg+xml">
            <link rel="alternate" type="text/markdown" href="{System.IO.Path.GetFileName(page.Path)}">
            <link rel="stylesheet" href="{root}site.css{stamp}">
            {styles}</head>
            <body>
            <header class="top">
            <button type="button" class="iconbtn needs-script" id="navtoggle" aria-label="Show or hide the navigation" aria-controls="side" aria-expanded="true">{Icons.Menu}</button>
            <a class="logo" href="{root}{home}">{Logo.Svg()}</a>
            <span class="grow"></span>
            <div class="searchbox needs-script" role="search">{Icons.Search}<input id="search" type="search" placeholder="Search the docs…" autocomplete="off" spellcheck="false" aria-label="Search the docs" role="combobox" aria-expanded="false" aria-controls="results" aria-autocomplete="list"><kbd>/</kbd><div id="results" role="listbox" aria-label="Search results" hidden></div></div>
            <span class="grow"></span>
            <button type="button" class="iconbtn needs-script" id="theme">{Icons.Moon}{Icons.Sun}</button>
            {topLinks}<a class="toplink repolink" href="https://github.com/bittercoder/lispish">{Icons.GitHub}<span>GitHub</span></a>
            </header>
            <script>{ShowThemeMode}</script>
            <div class="shell">
            <nav class="side" id="side" aria-label="Pages">
            {navigation}</nav>
            <script>{PlaceNavigation}</script>
            <main class="main">
            <article class="article">
            {banner}{page.Body}{footer}</article>
            </main>
            {toc}</div>
            <div id="scrim"></div>
            {Mount("mountThemeToggle", "theme.js", "document.getElementById('theme')")}{Mount("mountDocs", "docs.js", $"{{ root: '{root}', index: '{root}search-index.json{stamp}' }}")}{script}</body>
            </html>

            """;
    }

    private static string Current(Page link, Page page) => link.Path == page.Path ? " aria-current=\"page\"" : "";

    // The pages that are in no section, then each section, which is folded unless the page being read is in it. So is each
    // chapter of a section.
    private static string Navigation(Page page, IReadOnlyList<Page> sequence, string root)
    {
        var navigation = new StringBuilder();

        void Links(IEnumerable<Page> pages)
        {
            navigation.Append("<ul>\n");
            foreach (var other in pages)
            {
                var icon = other.Area.Length == 0 && other.Icon.Length > 0 ? NavIcons.Svg(other.Icon) : "";
                navigation.Append(
                    $"<li><a href=\"{root}{other.HtmlPath}\"{Current(other, page)}>{icon}{Encode(other.Label ?? other.Title)}</a></li>\n");
            }

            navigation.Append("</ul>\n");
        }

        void Fold(string kind, string key, string summary, IEnumerable<Page> pages)
        {
            var open = pages.Any(other => other.Path == page.Path) ? " open" : "";
            navigation.Append($"<details class=\"{kind}\" data-key=\"{Encode(key)}\"{open}>\n<summary>{summary}</summary>\n");
        }

        foreach (var area in sequence.GroupBy(other => other.Area))
        {
            if (area.Key.Length > 0)
            {
                var icon = area.First().Icon;
                Fold("area", area.Key, $"{(icon.Length > 0 ? NavIcons.Svg(icon) : "")}<span>{Encode(area.Key)}</span>", area);
            }

            foreach (var chapter in area.GroupBy(other => other.Chapter))
            {
                var folded = chapter.Key.Length > 0;
                if (folded) Fold("chapter", $"{area.Key}/{chapter.Key}", $"<span>{Encode(chapter.Key)}</span>", chapter);
                Links(chapter);
                if (folded) navigation.Append("</details>\n");
            }

            if (area.Key.Length > 0) navigation.Append("</details>\n");
        }

        return navigation.ToString();
    }

    // Run before the page is painted. theme.js and docs.js, which change what is remembered, come later. On a narrow
    // screen the navigation starts out of the way, as it is a drawer there.
    private const string ApplyTheme =
        "try{const t=localStorage.getItem('lispish-theme');" +
        "if(t==='light'||t==='dark')document.documentElement.dataset.theme=t}catch{}" +
        "{let n='open';try{n=localStorage.getItem('lispish-nav')==='closed'?'closed':'open'}catch{}" +
        "document.documentElement.dataset.nav=matchMedia('(max-width:52em)').matches?'closed':n}";

    // Run as soon as the navigation is there, before it is painted. What the reader unfolded is unfolded again, and the
    // navigation is scrolled to where it was left. What was unfolded for the page it was on is not remembered, or the
    // navigation would grow long again. Then, if the current page's link is out of sight, the link is put in the middle.
    // While the navigation is closed it has no width, so nothing is measured or scrolled until it is opened.
    private const string PlaceNavigation =
        "{const side=document.getElementById('side'),key='lispish-nav-scroll',opened='lispish-nav-open';" +
        "let kept=[];try{kept=JSON.parse(sessionStorage.getItem(opened))||[]}catch{}" +
        "for(const fold of side.querySelectorAll('details'))if(kept.includes(fold.dataset.key))fold.open=true;" +
        "side.addEventListener('click',event=>{const summary=event.target.closest('summary');if(!summary)return;" +
        "const fold=summary.parentElement;kept=kept.filter(name=>name!==fold.dataset.key);" +
        "if(!fold.open)kept.push(fold.dataset.key);" +
        "try{sessionStorage.setItem(opened,JSON.stringify(kept))}catch{}});" +
        "const place=()=>{if(!side.clientWidth)return;" +
        "try{side.scrollTop=+sessionStorage.getItem(key)||0}catch{}" +
        "const link=side.querySelector('[aria-current]');if(!link)return;" +
        "const a=link.getBoundingClientRect(),b=side.getBoundingClientRect();" +
        "if(a.top<b.top||a.bottom>b.bottom)side.scrollTop+=(a.top+a.bottom-b.top-b.bottom)/2};" +
        "place();let shown=side.clientWidth>0;" +
        "new ResizeObserver(()=>{const now=side.clientWidth>0;if(now&&!shown)place();shown=now}).observe(side);" +
        "addEventListener('pagehide',()=>{if(side.clientWidth)try{sessionStorage.setItem(key,side.scrollTop)}catch{}});" +
        "addEventListener('pageshow',event=>{if(event.persisted)place()})}";

    // For when a module of the Playground does not arrive, which would leave it saying it is loading for good.
    private const string PlaygroundFailed =
        "const said=document.querySelector('.lispish-loading');" +
        "if(said){said.className='';said.textContent='The Playground could not be loaded. Check your connection and reload the page.'}";

    // The theme button's icon shows the theme that is in use, from the start. theme.js, which comes later, keeps it so.
    private const string ShowThemeMode =
        "document.getElementById('theme').dataset.mode=document.documentElement.dataset.theme??" +
        "(matchMedia('(prefers-color-scheme: dark)').matches?'dark':'light')";

    private static class Icons
    {
        private const string Open = "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"";
        public const string GitHub = "<svg viewBox=\"0 0 16 16\" aria-hidden=\"true\"><path d=\"M8 0C3.58 0 0 3.58 0 8c0 3.54 2.29 6.53 5.47 7.59.4.07.55-.17.55-.38 0-.19-.01-.82-.01-1.49-2.01.37-2.53-.49-2.69-.94-.09-.23-.48-.94-.82-1.13-.28-.15-.68-.52-.01-.53.63-.01 1.08.58 1.23.82.72 1.21 1.87.87 2.33.66.07-.52.28-.87.51-1.07-1.78-.2-3.64-.89-3.64-3.95 0-.87.31-1.59.82-2.15-.08-.2-.36-1.02.08-2.12 0 0 .67-.21 2.2.82.64-.18 1.32-.27 2-.27s1.36.09 2 .27c1.53-1.04 2.2-.82 2.2-.82.44 1.1.16 1.92.08 2.12.51.56.82 1.27.82 2.15 0 3.07-1.87 3.75-3.65 3.95.29.25.54.73.54 1.48 0 1.07-.01 1.93-.01 2.2 0 .21.15.46.55.38A8.01 8.01 0 0 0 16 8c0-4.42-3.58-8-8-8Z\"/></svg>";
        public const string Menu = Open + "><path d=\"M4 7h16M4 12h16M4 17h16\"/></svg>";
        public const string Search = Open + "><circle cx=\"11\" cy=\"11\" r=\"7\"/><path d=\"m20 20-3.5-3.5\"/></svg>";
        public const string Moon = Open + " class=\"moon\"><path d=\"M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z\"/></svg>";
        public const string Sun = Open + " class=\"sun\"><circle cx=\"12\" cy=\"12\" r=\"4\"/><path d=\"M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4\"/></svg>";
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
