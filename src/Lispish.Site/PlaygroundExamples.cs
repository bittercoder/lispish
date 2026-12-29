using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lispish.Site;

/// <summary>A program that the Playground offers.</summary>
/// <param name="Id">The file's name, without its number and extension.</param>
/// <param name="Starter">The word on the chip of a program that the page offers at once, or null.</param>
/// <param name="Icon">The SVG drawing on the card of a program that is under "More examples", or null.</param>
public sealed record PlaygroundExample(
    string Id, string Title, string Code, string? Starter, string? Topic, string? Description, string? Icon,
    IReadOnlyList<string> Watches);

/// <summary>
/// Reads the examples of the Playground, a .lsp file each. A file starts with lines such as <c>;; title: Pipelines</c>,
/// then a blank line and the program. Files are taken in the order of their names.
/// </summary>
public static partial class PlaygroundExamples
{
    /// <summary>The most lines a program may have, so that it can be read at a glance.</summary>
    public const int MaxLines = 14;

    private static readonly string[] Keys = ["title", "starter", "topic", "description", "icon", "watch"];

    /// <exception cref="SiteException">A file is not written as an example is.</exception>
    public static IReadOnlyList<PlaygroundExample> Load(string folder)
    {
        var examples = Directory.EnumerateFiles(folder, "*.lsp")
            .Order(StringComparer.Ordinal)
            .Select(file => Read(folder, file))
            .ToList();
        var twice = examples.GroupBy(e => e.Id).FirstOrDefault(g => g.Count() > 1);
        if (twice is not null)
            throw new SiteException($"{folder}: two examples are called {twice.Key}. Rename one of the files");
        return examples;
    }

    /// <summary>The script that the Playground imports the examples from.</summary>
    public static string Module(IReadOnlyList<PlaygroundExample> examples)
    {
        var starters = examples.Where(e => e.Starter is not null)
            .Select(e => new { id = e.Id, name = e.Title, blurb = e.Starter, watches = e.Watches, code = e.Code });
        var library = examples.Where(e => e.Starter is null)
            .GroupBy(e => e.Topic)
            .Select(topic => new
            {
                topic = topic.Key,
                examples = topic.Select(e => new
                {
                    id = e.Id, name = e.Title, blurb = e.Description, icon = e.Icon, watches = e.Watches, code = e.Code
                })
            });
        return $"""
            // Made from examples/playground when the site is built.
            export const samples = {JsonSerializer.Serialize(starters)};
            export const library = {JsonSerializer.Serialize(library)};

            """;
    }

    private static PlaygroundExample Read(string folder, string file)
    {
        var name = Path.GetFileName(file);
        var lines = File.ReadAllText(file).ReplaceLineEndings("\n").TrimEnd().Split('\n');
        var headings = new Dictionary<string, string>();
        var watches = new List<string>();
        var at = 0;
        for (; at < lines.Length && lines[at].StartsWith(";;", StringComparison.Ordinal); at++)
        {
            var heading = Heading().Match(lines[at]);
            var key = heading.Groups["key"].Value;
            if (!heading.Success || !Keys.Contains(key))
                throw new SiteException(
                    $"{name}:{at + 1}: '{lines[at]}' is not a heading. Write ;; then one of {string.Join(", ", Keys)}, "
                    + "a colon and the value");
            if (key == "watch") watches.Add(heading.Groups["value"].Value);
            else if (!headings.TryAdd(key, heading.Groups["value"].Value))
                throw new SiteException($"{name}:{at + 1}: {key} is written twice. Keep one");
        }

        if (at == lines.Length || lines[at].Length > 0)
            throw new SiteException($"{name}:{at + 1}: leave a blank line between the headings and the program");
        var code = lines[(at + 1)..];
        if (code.Length > MaxLines)
            throw new SiteException(
                $"{name}: the program has {code.Length} lines, and an example may have {MaxLines}. Shorten it, or split "
                + "it into two examples");

        string Required(string key) => headings.GetValueOrDefault(key)
            ?? throw new SiteException($"{name}: the {key} heading is missing. Add a line such as ;; {key}: ...");

        var starter = headings.GetValueOrDefault("starter");
        var title = Required("title");
        var id = Number().Replace(Path.GetFileNameWithoutExtension(file), "");
        if (starter is not null)
            return new PlaygroundExample(id, title, string.Join('\n', code), starter, null, null, null, watches);

        var (topic, description, icon) = (Required("topic"), Required("description"), Required("icon"));
        var drawing = Path.Combine(folder, "icons", icon);
        if (!File.Exists(drawing))
            throw new SiteException($"{name}: there is no icons/{icon}. Add the drawing, or name one that is there");
        return new PlaygroundExample(
            id, title, string.Join('\n', code), null, topic, description, File.ReadAllText(drawing).Trim(), watches);
    }

    [GeneratedRegex("^;; (?<key>[a-z]+): (?<value>.*\\S)\\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex("^[0-9]+-")]
    private static partial Regex Number();
}
