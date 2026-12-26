using System.Text;

namespace Lispish.Rewrite;

internal static class Command
{
    private const string Usage =
        "usage: rewrite [--dry-run] [--only list] [--except list] [--as lsp|md|cs] paths...\n"
        + "  categories: defs, params, bindings, vectors, unquote, chars";

    private static readonly string[] Extensions = [".lsp", ".md", ".cs"];
    private static readonly string[] Skipped = ["bin", "obj", "node_modules", ".git"];

    private sealed class Misuse(string message) : Exception(message);

    private sealed record Request(bool DryRun, Options Options, string? Kind, IReadOnlyList<string> Paths);

    public static int Run(string[] arguments, TextWriter output)
    {
        try
        {
            Run(Parse(arguments), output);
            return 0;
        }
        catch (Misuse e)
        {
            output.WriteLine(e.Message);
            output.WriteLine(Usage);
            return 2;
        }
    }

    private static Request Parse(string[] arguments)
    {
        if (arguments is not ["rewrite", ..]) throw new Misuse("there is one command, rewrite");
        var dryRun = false;
        var categories = Options.All.Categories.ToHashSet();
        string? kind = null;
        var paths = new List<string>();
        for (var i = 1; i < arguments.Length; i++)
        {
            string Value() => ++i < arguments.Length ? arguments[i] : throw new Misuse($"{arguments[i - 1]} needs a value");
            switch (arguments[i])
            {
                case "--dry-run": dryRun = true; break;
                case "--only": categories.IntersectWith(Categories(Value())); break;
                case "--except": categories.ExceptWith(Categories(Value())); break;
                case "--as":
                    kind = "." + Value();
                    if (!Extensions.Contains(kind)) throw new Misuse("--as takes lsp, md or cs");
                    break;
                case ['-', ..]: throw new Misuse($"unknown option {arguments[i]}");
                default: paths.Add(arguments[i]); break;
            }
        }

        if (paths.Count == 0) throw new Misuse("no paths");
        return new Request(dryRun, new Options(categories), kind, paths);
    }

    private static IEnumerable<Category> Categories(string list) => list.Split(',').Select(name =>
        Enum.TryParse<Category>(name, ignoreCase: true, out var category) && category != Category.Indent
            ? category
            : throw new Misuse($"no category {name}"));

    private static IEnumerable<string> Files(string path)
    {
        if (File.Exists(path)) return [path];
        if (!Directory.Exists(path)) throw new Misuse($"no file or folder {path}");
        return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
            .Where(f => Extensions.Contains(Path.GetExtension(f))
                        && !Path.GetRelativePath(path, f).Split(Path.DirectorySeparatorChar).Any(Skipped.Contains))
            .Order(StringComparer.Ordinal);
    }

    private static void Run(Request request, TextWriter output)
    {
        var files = request.Paths.SelectMany(Files).ToList();
        var totals = new SortedDictionary<Category, int>();
        var unsure = new Dictionary<string, int>();
        var changed = 0;
        foreach (var path in files)
        {
            var bytes = File.ReadAllBytes(path);
            var marked = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
            var text = Encoding.UTF8.GetString(bytes.AsSpan(marked ? Encoding.UTF8.Preamble.Length : 0));
            var result = Rewrite(path, request.Kind ?? Path.GetExtension(path), text, request.Options);

            var counts = result.Edits.Where(e => e.Category != Category.Indent)
                .CountBy(e => e.Category).OrderBy(c => c.Key).ToList();
            if (result.Text != text)
            {
                changed++;
                output.WriteLine($"{path}: {string.Join(", ", counts.Select(c => $"{Name(c.Key)} {c.Value}"))}");
                foreach (var (category, count) in counts)
                    totals[category] = totals.GetValueOrDefault(category) + count;
                if (!request.DryRun) File.WriteAllText(path, result.Text, new UTF8Encoding(marked));
            }

            var lines = new LineMap(text);
            foreach (var note in result.Notes)
            {
                output.WriteLine($"  {path}:{lines.At(note.Offset).Line}: {note.Message}");
                var kind = Kind(note.Message);
                unsure[kind] = unsure.GetValueOrDefault(kind) + 1;
            }
        }

        output.WriteLine();
        output.WriteLine($"{files.Count} files read, {changed} {(request.DryRun ? "would change" : "changed")}");
        output.WriteLine($"edits: {string.Join(", ", totals.Select(c => $"{Name(c.Key)} {c.Value}"))}");
        output.WriteLine($"unsure: {unsure.Values.Sum()}");
        foreach (var (kind, count) in unsure.OrderByDescending(u => u.Value))
            output.WriteLine($"  {count} {kind}");
    }

    private static string Name(Category category) => category.ToString().ToLowerInvariant();

    // The message without the names and code that are particular to the place.
    private static string Kind(string message) =>
        message.EndsWith("takes Common Lisp input, whose shapes are not converted", StringComparison.Ordinal)
            ? "a macro takes Common Lisp input, whose shapes are not converted"
            : message.StartsWith("inline code", StringComparison.Ordinal) ? "inline code has the old syntax"
            : message.Split(" (")[0];

    private static FileRewrite Rewrite(string path, string kind, string text, Options options)
    {
        var commonLisp = Path.GetFileName(path).Contains("CommonLisp", StringComparison.Ordinal);
        try
        {
            switch (kind)
            {
                case ".md":
                    return MarkdownFile.Rewrite(text, options);
                case ".cs":
                    var result = CSharpFile.Rewrite(text, options, commonLisp);
                    var mention = text.IndexOf("lispish.common-lisp", StringComparison.Ordinal);
                    return mention < 0
                        ? result
                        : result with
                        {
                            Notes =
                            [
                                .. result.Notes.Append(new Note(mention,
                                        "the file uses Common Lisp mode: check the literals that are run in it"))
                                    .OrderBy(n => n.Offset)
                            ]
                        };
                default:
                    var lsp = Rewriter.Rewrite(text, options);
                    return new FileRewrite(lsp.Text, lsp.Edits, lsp.Notes);
            }
        }
        catch (ReadException e)
        {
            return new FileRewrite(text, [], [new Note(e.Offset, $"not read ({e.Message})")]);
        }
    }
}
