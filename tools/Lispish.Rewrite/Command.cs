using System.Text;

namespace Lispish.Rewrite;

internal static class Command
{
    private const string Usage =
        "usage: rewrite [--dry-run] [--only list] [--except list] [--as lsp|md|cs] paths...\n"
        + "  categories: defs, params, bindings, vectors, unquote, chars";

    private static readonly string[] Extensions = [".lsp", ".md", ".cs"];
    private static readonly string[] Skipped = ["bin", "obj", "node_modules", ".git", "worktrees"];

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

    private static IEnumerable<string> Files(string path, string? kind)
    {
        if (File.Exists(path))
            return kind is not null || Extensions.Contains(Path.GetExtension(path))
                ? [path]
                : throw new Misuse($"{path} is not .lsp, .md or .cs: say which it is with --as");
        if (!Directory.Exists(path)) throw new Misuse($"no file or folder {path}");
        return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
            .Where(f => Extensions.Contains(Path.GetExtension(f))
                        && !Path.GetRelativePath(path, f).Split(Path.DirectorySeparatorChar).Any(Skipped.Contains))
            .Order(StringComparer.Ordinal);
    }

    private static void Run(Request request, TextWriter output)
    {
        var files = request.Paths.SelectMany(path => Files(path, request.Kind)).ToList();
        var totals = new SortedDictionary<Category, int>();
        var unsure = new Dictionary<NoteKind, int>();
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
                unsure[note.Kind] = unsure.GetValueOrDefault(note.Kind) + 1;
            }
        }

        output.WriteLine();
        output.WriteLine($"{files.Count} files read, {changed} {(request.DryRun ? "would change" : "changed")}");
        output.WriteLine($"edits: {string.Join(", ", totals.Select(c => $"{Name(c.Key)} {c.Value}"))}");
        output.WriteLine($"unsure: {unsure.Values.Sum()}");
        foreach (var (kind, count) in unsure.OrderByDescending(u => u.Value))
            output.WriteLine($"  {count} {Label(kind)}");
    }

    private static string Name(Category category) => category.ToString().ToLowerInvariant();

    private static string Label(NoteKind kind) => kind switch
    {
        NoteKind.Comment => "a comment has the old syntax",
        NoteKind.String => "a string has the old syntax",
        NoteKind.InlineCode => "inline code has the old syntax",
        NoteKind.OtherBlock => "a block that is not rewritten has the old syntax",
        NoteKind.ReplOutput => "repl output has the old syntax",
        NoteKind.NotCode => "a literal mentions the old syntax but is not code",
        NoteKind.LeftLiteral => "a literal seems to have the old syntax and is left",
        NoteKind.UnfinishedLiteral => "unfinished code was rewritten",
        NoteKind.Unreadable => "not read",
        NoteKind.Hole => "an edit would fall inside a hole",
        NoteKind.NotWrittenOut => "a name, parameter list or bindings not written out",
        NoteKind.BareComma => "a comma outside a backquote",
        NoteKind.CommonLispBindings => "bindings start with a list, as Common Lisp's do",
        NoteKind.CommonLispInput => "a macro takes Common Lisp input, whose shapes are not converted",
        NoteKind.CommonLispCheck => "check what is run in Common Lisp mode",
        NoteKind.MacroShape => "a macro shape describes a binding list",
        NoteKind.QuotedData => "an old form in quoted data",
        NoteKind.OldName => "an old name used other than to call it",
        NoteKind.NewName => "a new name used as an ordinary one",
        NoteKind.NewReaderSyntax => "there is already new reader syntax",
        NoteKind.NotAFunction => "define-async of what is not a function",
        _ => kind.ToString()
    };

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
                                .. result.Notes.Append(new Note(mention, NoteKind.CommonLispCheck,
                                        "the file uses Common Lisp mode: check the literals that are run in it"))
                                    .OrderBy(n => n.Offset)
                            ]
                        };
                default:
                    return Rewriter.Rewrite(text, options);
            }
        }
        catch (ReadException e)
        {
            return new FileRewrite(text, [], [new Note(e.Offset, NoteKind.Unreadable, $"not read ({e.Message})")]);
        }
    }
}
