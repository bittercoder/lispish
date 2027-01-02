using System.Text;
using System.Text.RegularExpressions;
using Lispish.Playground;

namespace Lispish.Site;

/// <summary>
/// The reference of every name the language has, made from the language itself: a page for each chapter that
/// reference.txt lays out, and an index of all the names. The pages are Markdown, as the others are.
/// </summary>
public static class ReferenceBuilder
{
    // See is lines of a page and the names that it is the guide to.
    private sealed record Chapter(string Title, string[] Areas, string[] Kinds, string[] Names, string[] Guide, List<string[]> See)
    {
        public string Slug => Regex.Replace(Title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        public string Path => $"reference/{Slug}.md";
    }

    private sealed record Placed(ReferenceEntry Entry, string Id);

    /// <summary>The page that lists every name and links to the chapters, and a page for each chapter.</summary>
    /// <param name="guide">The pages of the guide, which entries link to.</param>
    public static IReadOnlyList<Page> Pages(
        string layout, IReadOnlyList<ReferenceEntry> entries, IReadOnlyList<Page>? guide = null,
        Func<string, IReadOnlyList<PlaygroundOutput>?>? run = null)
    {
        var chapters = ReadChapters(layout);
        var placed = Place(chapters, entries);
        var links = new GuideLinks(guide ?? [], chapters);

        var pages = new List<Page> { Page.Parse("reference/index.md", Index(chapters, placed), run) };
        pages.AddRange(chapters.Select(chapter =>
            Page.Parse(chapter.Path, ChapterPage(chapter, placed[chapter], links), run)));
        return pages;
    }

    /// <summary>
    /// Every name on a line of its own, with its kind, how a call is written, what it does and where its entry is, for
    /// a program to search.
    /// </summary>
    public static string NameList(string layout, IReadOnlyList<ReferenceEntry> entries)
    {
        var chapters = ReadChapters(layout);
        var placed = Place(chapters, entries);
        var lines = chapters.SelectMany(c => placed[c].Select(p => (Chapter: c, Placed: p)))
            .OrderBy(x => x.Placed.Entry.Name, StringComparer.Ordinal).ThenBy(x => x.Placed.Id, StringComparer.Ordinal)
            .Select(x => string.Join(" | ",
                x.Placed.Entry.Name, KindLabel(x.Placed.Entry.Kind), OneLine(x.Placed.Entry.Signature),
                OneLine(Summary(x.Placed.Entry.Doc)), $"{x.Chapter.Slug}.md#{x.Placed.Id}"));
        return "name | kind | call | what it does | entry\n" + string.Join('\n', lines) + "\n";

        static string OneLine(string? text) => Regex.Replace(text ?? "", @"\s+", " ").Trim();
    }

    private static List<Chapter> ReadChapters(string layout)
    {
        var chapters = new List<Chapter>();
        string? title = null;
        Dictionary<string, List<string[]>> parts = [];

        void Finish()
        {
            if (title is null) return;
            string[] Of(string key) => [.. parts.GetValueOrDefault(key)?.SelectMany(line => line) ?? []];
            chapters.Add(new Chapter(title, Of("area"), Of("kind"), Of("names"), Of("guide"), parts.GetValueOrDefault("see") ?? []));
            parts = [];
        }

        foreach (var line in layout.Split('\n').Select(l => l.Trim()))
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                Finish();
                title = line[1..^1];
            }
            else if (line.IndexOf(':') is > 0 and var colon && title is not null
                && line[..colon] is "area" or "kind" or "names" or "guide" or "see")
            {
                var key = line[..colon];
                if (!parts.TryGetValue(key, out var lines)) parts[key] = lines = [];
                lines.Add(line[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries));
            }
            else throw new SiteException($"reference.txt: cannot read '{line}'");
        }

        Finish();
        return chapters;
    }

    // Each entry goes on the one chapter that asks for it, by its name, its file or its kind. Every name must be placed.
    private static Dictionary<Chapter, List<Placed>> Place(List<Chapter> chapters, IReadOnlyList<ReferenceEntry> entries)
    {
        var known = entries.Select(e => e.Name).ToHashSet();
        var unknown = chapters.SelectMany(c => c.Names).Where(n => !known.Contains(n)).Distinct().ToList();
        if (unknown.Count > 0)
            throw new SiteException($"reference.txt lists {string.Join(", ", unknown)}, which the language does not define");

        var result = chapters.ToDictionary(c => c, _ => new List<Placed>());
        var lost = new List<string>();
        var twice = new List<string>();
        var seen = new Dictionary<string, int>();
        foreach (var entry in entries)
        {
            // A type shares its name with the function that makes one, so names are for what is not a type.
            var isType = entry.Kind is "built-in-type" or "record-type" or "type-alias";
            var wanted = chapters.Where(c => !isType && c.Names.Contains(entry.Name) || c.Kinds.Contains(entry.Kind)
                || entry.Area is not null && c.Areas.Contains(entry.Area)).ToList();
            if (wanted.Count == 0) lost.Add($"{entry.Name} ({entry.Kind})");
            else if (wanted.Count > 1) twice.Add($"{entry.Name} is on {string.Join(" and ", wanted.Select(c => c.Title))}");
            else
            {
                // A record type and its constructor share a name, so the second is told apart by its kind.
                var count = seen[entry.Name] = seen.GetValueOrDefault(entry.Name) + 1;
                // So is a type, such as Flow, whose name differs only in case from that of something else, such as flow.
                var alike = (isType || entry.Kind == "value") && known.Any(n => n != entry.Name && n.Equals(entry.Name, StringComparison.OrdinalIgnoreCase));
                result[wanted[0]].Add(new Placed(entry, count == 1 && !alike ? Slug(entry.Name) : $"{Slug(entry.Name)}-{entry.Kind}"));
            }
        }

        if (twice.Count > 0) throw new SiteException("reference.txt puts a name on two chapters: " + string.Join("; ", twice));
        if (lost.Count > 0) throw new SiteException("reference.txt does not place: " + string.Join(", ", lost));
        var ids = result.Values.SelectMany(p => p).GroupBy(p => p.Id.ToLowerInvariant()).FirstOrDefault(g => g.Count() > 1);
        if (ids is not null) throw new SiteException($"The names {string.Join(" and ", ids.Select(p => p.Entry.Name))} have the same anchor");
        return result;
    }

    // An address a heading can have, which the characters of Lispish names are not all fit for.
    public static string Slug(string name)
    {
        var id = new StringBuilder();
        foreach (var c in name)
            id.Append(c switch
            {
                '?' => "_q", '!' => "_x", '*' => "_star", '+' => "_plus", '>' => "_gt", '<' => "_lt", '=' => "_eq",
                '/' => "_slash", '%' => "_pct", '&' => "_amp", '$' => "_dollar", '.' => "_dot", ':' => "_colon",
                var l when char.IsAsciiLetterOrDigit(l) || l == '-' => l.ToString(),
                _ => $"_u{(int)c:x}"
            });
        // An address that does not start with a letter, as - and + do not, is not one every parser takes.
        return name.Length > 0 && char.IsAsciiLetter(name[0]) ? id.ToString() : "op-" + id;
    }

    private static string Index(List<Chapter> chapters, Dictionary<Chapter, List<Placed>> placed)
    {
        var text = new StringBuilder("# Reference\n\n");
        text.Append("Every name the language has, made from the language itself, so that it is complete: each is here with how a call is written, what it does, ")
            .Append("and for what is written in Lispish, its definition. A macro also shows what a call of it expands to.\n\n");
        text.Append("## Chapters\n\n");
        foreach (var chapter in chapters)
            text.Append($"- [{chapter.Title}]({chapter.Slug}.md): {placed[chapter].Count} names\n");
        text.Append("\n## All the names\n\n<div class=\"reference-names\">\n\n| Name | Kind | What it does |\n|---|---|---|\n");
        var all = chapters.SelectMany(c => placed[c].Select(p => (Chapter: c, Placed: p)))
            .OrderBy(x => x.Placed.Entry.Name, StringComparer.Ordinal).ThenBy(x => x.Placed.Id, StringComparer.Ordinal);
        foreach (var (chapter, p) in all)
            text.Append($"| [`{p.Entry.Name}`]({chapter.Slug}.md#{p.Id}) | {KindLabel(p.Entry.Kind)} | {Escape(Summary(p.Entry.Doc))} |\n");
        text.Append("\n</div>\n");
        return text.ToString();
    }

    private static string ChapterPage(Chapter chapter, List<Placed> entries, GuideLinks links)
    {
        var text = new StringBuilder($"# {chapter.Title}\n\n");
        var files = chapter.Areas.Select(a => $"`lib/core/{a}.lsp`").ToList();
        text.Append(files.Count > 0
            ? $"{entries.Count} names, written in Lispish in {string.Join(", ", files)}{(entries.Any(e => e.Entry.Area is null) ? ", and built into the language" : "")}.\n\n"
            : $"{entries.Count} names, built into the language.\n\n");
        text.Append("[All the names](index.md)\n\n");
        if (chapter.Guide.Length > 0)
            text.Append($"In the guide: {string.Join(", ", chapter.Guide.Select(links.Link))}\n\n");

        foreach (var (entry, id) in entries.OrderBy(p => p.Entry.Name, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            text.Append($"## `{entry.Name}` {{#{id}}}\n\n");
            text.Append($"*{KindLabel(entry.Kind)}*, {(entry.Area is null ? "built into the language" : $"defined in `lib/core/{entry.Area}.lsp`")}\n\n");
            if (entry.Signature is not null) text.Append($"```lisp show\n{entry.Signature}\n```\n\n");
            if (!string.IsNullOrWhiteSpace(entry.Doc)) text.Append($"{Escape(entry.Doc)}\n\n");
            var guide = links.Curated(entry.Name, chapter);
            if (guide.Count > 0) text.Append($"In the guide: {string.Join(", ", guide)}\n\n");
            var used = links.Used(entry.Name, guide);
            if (used.Count > 0) text.Append($"Used in: {string.Join(", ", used)}\n\n");

            if (entry.Expansion is not null)
            {
                var call = Regex.Replace(entry.Signature ?? $"({entry.Name})", @"& ([^\s()]+)", "$1-1 $1-2");
                text.Append($"A call such as this expands once to:\n\n```lisp show\n{call}\n; expands to\n{Formatter.Format(Regex.Replace(entry.Expansion, @"__\d+\b", "#"), 80).TrimEnd()}\n```\n\n");
            }

            if (entry.Definition is not null)
                text.Append($"<details>\n<summary>Definition</summary>\n\n```lisp show\n{entry.Definition.TrimEnd()}\n```\n\n</details>\n\n");
        }

        return text.ToString();
    }

    // Where the guide says something about a name: the page that is about it, the pages that reference.txt says are,
    // and the sections whose code or text uses it.
    private sealed class GuideLinks
    {
        private readonly Dictionary<string, Page> _pages;
        private readonly Chapter[] _chapters;

        public GuideLinks(IReadOnlyList<Page> guide, IReadOnlyList<Chapter> chapters)
        {
            _pages = guide.Where(p => p.Path != "index.md").ToDictionary(p => p.Path);
            _chapters = [.. chapters];
            foreach (var path in chapters.SelectMany(c => c.Guide.Concat(c.See.Select(l => l[0]))).Distinct())
                if (guide.Count > 0 && !_pages.ContainsKey(path))
                    throw new SiteException($"reference.txt links to {path}, which there is no page for");
        }

        /// <summary>A link to a page, or a section of it, written from a page of the reference.</summary>
        public string Link(string path) => _pages.TryGetValue(path, out var page) ? Link(page, null) : $"`{path}`";

        private static string Link(Page page, SearchEntry? section) =>
            $"[{Escape(section is null || section.Heading == page.Title ? page.Title : $"{page.Title} › {section.Heading}")}](../{page.Path}{(section is { Id.Length: > 0 } ? "#" + section.Id : "")})";

        /// <summary>The page that is named for the entry, and those that reference.txt says are about it.</summary>
        public List<string> Curated(string name, Chapter chapter)
        {
            var found = new List<string>();
            if (_pages.TryGetValue($"{name}.md", out var named)) found.Add(Link(named, null));
            foreach (var line in chapter.See.Where(l => l.Skip(1).Contains(name)))
                if (_pages.TryGetValue(line[0], out var page) && !found.Contains(Link(page, null))) found.Add(Link(page, null));
            return found;
        }

        /// <summary>The sections of other pages that use the name in code, or write it in code in their text; the best of each page.</summary>
        public List<string> Used(string name, List<string> alreadyLinked)
        {
            if (!name.Any(char.IsAsciiLetter)) return []; // a symbol such as + is in the text of too many pages to mean anything
            var call = new System.Text.RegularExpressions.Regex(@"\(" + System.Text.RegularExpressions.Regex.Escape(name) + @"(?=[\s)]|$)",
                System.Text.RegularExpressions.RegexOptions.Multiline);
            var found = new List<(int Score, int Order, string Link)>();
            var order = 0;
            foreach (var page in _pages.Values)
            {
                order++;
                SearchEntry? best = null;
                var top = 0;
                foreach (var section in page.Entries)
                {
                    var score = call.Matches(section.Code).Count
                        + 2 * section.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(w => w.Trim("().,;:'\"`".ToCharArray()) == name);
                    if (score > top) (best, top) = (section, score);
                }

                if (best is not null && !alreadyLinked.Contains(Link(page, null))) found.Add((top, order, Link(page, best)));
            }

            return [.. found.OrderByDescending(f => f.Score).ThenBy(f => f.Order).Take(4).Select(f => f.Link)];
        }
    }

    private static string KindLabel(string kind) => kind switch
    {
        "special-form" => "special form",
        "generic" => "generic function",
        "built-in-type" => "built-in type",
        "record-type" => "record type",
        "type-alias" => "type alias",
        _ => kind
    };

    // The first sentence of a doc, for a table.
    private static string Summary(string? doc)
    {
        if (string.IsNullOrWhiteSpace(doc)) return "";
        var end = doc.IndexOf(". ", StringComparison.Ordinal);
        var sentence = end < 0 ? doc : doc[..(end + 1)];
        return sentence.Length > 160 ? sentence[..157] + "..." : sentence;
    }

    // What Markdown would take for markup, in text that is only to be read.
    private static string Escape(string? text) =>
        Regex.Replace(text ?? "", @"([\\`*_{}\[\]<>#|])", "\\$1").Replace("\n", " ");
}
