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
    private sealed record Chapter(string Title, string[] Areas, string[] Kinds, string[] Names)
    {
        public string Slug => Regex.Replace(Title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        public string Path => $"reference/{Slug}.md";
    }

    private sealed record Placed(ReferenceEntry Entry, string Id);

    /// <summary>The page that lists every name and links to the chapters, and a page for each chapter.</summary>
    public static IReadOnlyList<Page> Pages(
        string layout, IReadOnlyList<ReferenceEntry> entries, Func<string, IReadOnlyList<PlaygroundOutput>?>? run = null)
    {
        var chapters = ReadChapters(layout);
        var placed = Place(chapters, entries);

        var pages = new List<Page> { Page.Parse("reference/index.md", Index(chapters, placed), run) with { Chapter = "Reference" } };
        pages.AddRange(chapters.Select(chapter =>
            Page.Parse(chapter.Path, ChapterPage(chapter, placed[chapter]), run) with { Chapter = "Reference" }));
        return pages;
    }

    private static List<Chapter> ReadChapters(string layout)
    {
        var chapters = new List<Chapter>();
        string? title = null;
        Dictionary<string, string[]> parts = [];

        void Finish()
        {
            if (title is null) return;
            string[] Of(string key) => parts.GetValueOrDefault(key) ?? [];
            chapters.Add(new Chapter(title, Of("area"), Of("kind"), Of("names")));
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
                && line[..colon] is "area" or "kind" or "names")
            {
                parts[line[..colon]] = line[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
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
                result[wanted[0]].Add(new Placed(entry, count == 1 ? Slug(entry.Name) : $"{Slug(entry.Name)}-{entry.Kind}"));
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

    private static string ChapterPage(Chapter chapter, List<Placed> entries)
    {
        var text = new StringBuilder($"# {chapter.Title}\n\n");
        var files = chapter.Areas.Select(a => $"`lib/core/{a}.lsp`").ToList();
        text.Append(files.Count > 0
            ? $"{entries.Count} names, written in Lispish in {string.Join(", ", files)}{(entries.Any(e => e.Entry.Area is null) ? ", and built into the language" : "")}.\n\n"
            : $"{entries.Count} names, built into the language.\n\n");
        text.Append("[All the names](index.md)\n\n");

        foreach (var (entry, id) in entries.OrderBy(p => p.Entry.Name, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            text.Append($"## `{entry.Name}` {{#{id}}}\n\n");
            text.Append($"*{KindLabel(entry.Kind)}*, {(entry.Area is null ? "built into the language" : $"defined in `lib/core/{entry.Area}.lsp`")}\n\n");
            if (entry.Signature is not null) text.Append($"```lisp show\n{entry.Signature}\n```\n\n");
            if (!string.IsNullOrWhiteSpace(entry.Doc)) text.Append($"{Escape(entry.Doc)}\n\n");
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
