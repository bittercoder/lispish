using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>
/// <c>lispish doc</c>: what a name does, a page of the documentation, or what is found for some words, from the version
/// that is running and with no network.
/// </summary>
internal static partial class Documentation
{
    private const int NamesShown = 20, SectionsShown = 10;

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Files = new(Unpack);

    // The pages of site/, by their file names.
    private static IReadOnlyDictionary<string, string> Unpack()
    {
        using var zip = new ZipArchive(
            typeof(Documentation).Assembly.GetManifestResourceStream("Lispish.docs.zip")!, ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd().ReplaceLineEndings("\n");
        });
    }

    /// <summary>Returns the exit code.</summary>
    /// <param name="words">A name, a page as <c>errors.md</c>, or the words to search for; none for the list of pages.</param>
    /// <param name="make">What makes an evaluator, which a host that adds forms of its own gives.</param>
    public static int Run(
        IReadOnlyList<string> words, bool search, TextWriter output, TextWriter errors, string program = "lispish",
        bool color = false, Func<Evaluator>? make = null)
    {
        if (words.Count == 0)
        {
            output.Write(Contents(program));
            return 0;
        }

        var evaluator = (make ?? (() => new Evaluator()))();
        LoadPackages(evaluator, errors, color);
        if (search)
        {
            output.Write(Search(words, evaluator.Reference(), program));
            return 0;
        }

        var wanted = words[0];
        if (wanted.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && Page(wanted) is { } asked)
        {
            output.Write(asked);
            return 0;
        }

        var entries = evaluator.Reference();
        var named = entries.Where(e => e.Name == wanted).ToList();
        if (named.Count > 0)
        {
            output.Write(string.Join('\n', named.Select(e => Describe(evaluator, e, program))));
            return 0;
        }

        if (Page(wanted + ".md") is { } page)
        {
            output.Write(page);
            return 0;
        }

        try
        {
            var near = Suggest.Similar(wanted, [.. entries.Select(e => e.Name), .. PageNames().Select(p => p[..^3])]);
            throw EvalException.CommandLine($"doc: there is no name or page called {wanted}", "Nothing by that name",
                Suggest.DidYouMean(near) ?? $"Search for it with {program} doc --search {wanted}.");
        }
        catch (EvalException e)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    // What a project's packages add is known once they are loaded, which runs none of the program.
    private static void LoadPackages(Evaluator evaluator, TextWriter errors, bool color)
    {
        if (Project.Find(".") is not { } file) return;
        try
        {
            Project.Open(file, evaluator);
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
        }
    }

    private static IEnumerable<string> PageNames() =>
        Files.Value.Keys.Where(f => f.EndsWith(".md", StringComparison.Ordinal)).Order(StringComparer.Ordinal);

    private static string? Page(string file) =>
        Files.Value.TryGetValue(file, out var markdown) ? DocPages.Plain(DocTokens.Fill(markdown)) : null;

    private static string Title(string markdown) =>
        TitleLine().Match(markdown) is { Success: true } found ? found.Groups[1].Value : "";

    // The pages in the order of the site's navigation, with their chapters.
    private static string Contents(string program)
    {
        var text = new StringBuilder($"""
            {program} doc <name>               what a name does, as {program} doc swap!
            {program} doc <page>.md            a page, as {program} doc errors.md
            {program} doc --search <words>     names and pages that mention the words
            {program} doc agents               the primer for coding agents

            Pages:

            """);
        foreach (var line in Files.Value["nav.txt"].Split('\n').Select(l => l.Trim()))
        {
            if (line.StartsWith('[') && line.EndsWith(']')) text.Append($"\n{line[1..^1]}\n");
            var file = line.Split(' ')[0].TrimStart('@');
            if (Files.Value.TryGetValue(file, out var markdown))
                text.Append($"  {file,-28} {Title(markdown)}\n");
        }

        return text.ToString();
    }

    private static string Describe(Evaluator evaluator, ReferenceEntry entry, string program)
    {
        var text = new StringBuilder($"{entry.Name}  ({entry.Kind.Replace('-', ' ')})\n");
        if (entry.Signature is not null) text.Append($"\n{entry.Signature}\n");
        if (!string.IsNullOrWhiteSpace(entry.Doc)) text.Append($"\n{entry.Doc}\n");
        if (evaluator.ExampleOf(entry.Name) is { } example)
            text.Append($"\nExample:\n\n  {example.TrimEnd().Replace("\n", "\n  ")}\n");
        var guides = Guides(entry.Name).Select(page => $"{program} doc {page}").ToList();
        if (guides.Count > 0) text.Append($"\nGuide: {string.Join(", ", guides)}\n");
        return text.ToString();
    }

    // The page named for it, and those that reference.txt says are about it.
    private static IEnumerable<string> Guides(string name) =>
        (Files.Value.ContainsKey($"{name}.md") ? [$"{name}.md"] : Array.Empty<string>())
        .Concat(Files.Value["reference.txt"].Split('\n')
            .Where(l => l.StartsWith("see:", StringComparison.Ordinal))
            .Select(l => l[4..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(l => l.Skip(1).Contains(name))
            .Select(l => l[0]))
        .Distinct();

    // Every word has to be there. A match in the name, or in a heading, comes first.
    private static string Search(IReadOnlyList<string> words, IReadOnlyList<ReferenceEntry> entries, string program)
    {
        var terms = words.SelectMany(w => w.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        bool All(string text) => terms.All(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));
        int Count(string text) => terms.Count(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));

        var names = entries.Where(e => All($"{e.Name} {e.Doc}"))
            .OrderByDescending(e => Count(e.Name)).ThenBy(e => e.Name, StringComparer.Ordinal).ToList();
        var sections = PageNames()
            .SelectMany(file => Sections(Page(file)!).Select(s => (File: file, s.Heading, s.Text)))
            .Where(s => All(s.Text))
            .OrderByDescending(s => Count(s.Heading)).ThenByDescending(s => Occurrences(s.Text, terms))
            .ThenBy(s => s.File, StringComparer.Ordinal).ToList();

        if (names.Count == 0 && sections.Count == 0)
            return $"Nothing mentions {string.Join(" and ", terms)}. Try fewer or other words.\n";

        var text = new StringBuilder();
        if (names.Count > 0) text.Append($"Names (more with: {program} doc <name>)\n");
        foreach (var entry in names.Take(NamesShown))
            text.Append($"  {entry.Name,-24} {FirstLine(entry.Doc)}".TrimEnd() + "\n");
        if (names.Count > NamesShown) text.Append($"  and {names.Count - NamesShown} more\n");
        if (sections.Count > 0) text.Append($"{(names.Count > 0 ? "\n" : "")}Pages (read with: {program} doc <page>)\n");
        foreach (var section in sections.Take(SectionsShown))
            text.Append($"  {section.File,-28} {section.Heading}\n");
        if (sections.Count > SectionsShown) text.Append($"  and {sections.Count - SectionsShown} more sections\n");
        return text.ToString();
    }

    private static int Occurrences(string text, string[] terms) =>
        terms.Sum(t => Regex.Count(text, Regex.Escape(t), RegexOptions.IgnoreCase));

    // A page cut at its headings of the first two levels, leaving alone the lines of code that start with #.
    private static IEnumerable<(string Heading, string Text)> Sections(string markdown)
    {
        string title = Title(markdown), heading = title;
        var text = new StringBuilder();
        var fenced = false;
        foreach (var line in markdown.Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal)) fenced = !fenced;
            if (!fenced && line.StartsWith("## ", StringComparison.Ordinal))
            {
                yield return (heading, text.ToString());
                heading = $"{title} > {line[3..]}";
                text.Clear();
            }

            text.Append(line).Append('\n');
        }

        yield return (heading, text.ToString());
    }

    private static string FirstLine(string? doc)
    {
        var text = (doc ?? "").Replace('\n', ' ');
        var end = text.IndexOf(". ", StringComparison.Ordinal);
        var sentence = end < 0 ? text : text[..(end + 1)];
        return sentence.Length > 90 ? sentence[..87] + "..." : sentence;
    }

    [GeneratedRegex(@"^# (.+?)\s*(\{[^{}]*\})?$", RegexOptions.Multiline)]
    private static partial Regex TitleLine();
}
