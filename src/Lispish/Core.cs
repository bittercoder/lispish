namespace Lispish;

/// <summary>One file of the core library: its name, the names of the files it needs, and its code.</summary>
internal sealed record CoreFile(string Name, IReadOnlyList<string> Needs, IReadOnlyList<SExprBase> Forms);

/// <summary>
/// The part of the language that is written in itself: the files in lib/core, embedded in the assembly. A file says what it
/// uses from the others with a first form (needs name...), and is loaded after those. Its code has positions that
/// errors do not show (see <see cref="SourcePosition.IsKnown"/>), so that an error in it is reported where the program
/// called it, while a debugger can still stop in it.
/// </summary>
internal static class Core
{
    private const string Prefix = "Lispish.core.";

    /// <summary>The files, in the order they are loaded.</summary>
    public static IReadOnlyList<CoreFile> Files { get; } = Order(ReadEmbedded());

    /// <summary>The code of every file, in the order the files are loaded.</summary>
    public static IReadOnlyList<SExprBase> Definitions { get; } = [.. Files.SelectMany(f => f.Forms)];

    /// <summary>A file read from its source. A first form (needs name...) is not part of its code.</summary>
    public static CoreFile Read(string name, string source)
    {
        // Positions are kept, as a debugger steps through the file, but errors see them as unknown (SourcePosition.IsKnown).
        var file = SourcePosition.InternEmbedded(EmbeddedSources.CoreId(name), source);
        var forms = Parser.ParseAll(source, file, 0).ToList();
        var needs = new List<string>();
        if (forms.Count > 0 && forms[0] is List { Count: > 0 } first && first.First() is Symbol { Name: "needs" })
        {
            needs.AddRange(first.Skip(1).Select(n => n is Symbol s
                ? s.Name
                : throw new InvalidOperationException($"{name}: needs expects names of files")));
            forms.RemoveAt(0);
        }
        return new CoreFile(name, needs, forms);
    }

    /// <summary>The files in an order where each comes after those it needs, and otherwise by name.</summary>
    public static IReadOnlyList<CoreFile> Order(IEnumerable<CoreFile> files)
    {
        var byName = files.ToDictionary(f => f.Name);
        var done = new HashSet<string>();
        var result = new List<CoreFile>();
        var path = new List<string>();

        void Visit(CoreFile file)
        {
            if (done.Contains(file.Name)) return;
            if (path.Contains(file.Name))
            {
                var cycle = path.Skip(path.IndexOf(file.Name)).Order(StringComparer.Ordinal);
                throw new InvalidOperationException($"Core files need each other: {string.Join(", ", cycle)}");
            }
            path.Add(file.Name);
            foreach (var need in file.Needs.Order(StringComparer.Ordinal))
                Visit(byName.TryGetValue(need, out var needed)
                    ? needed
                    : throw new InvalidOperationException($"Core file {file.Name} needs {need}, which there is no file for"));
            path.RemoveAt(path.Count - 1);
            done.Add(file.Name);
            result.Add(file);
        }

        foreach (var file in byName.Values.OrderBy(f => f.Name, StringComparer.Ordinal)) Visit(file);
        return result;
    }

    /// <summary>A file and, before it, all that it needs, directly or not.</summary>
    public static IReadOnlyList<CoreFile> Closure(string name)
    {
        var byName = Files.ToDictionary(f => f.Name);
        var needed = new HashSet<string>();
        void Add(string n)
        {
            if (!needed.Add(n)) return;
            foreach (var need in byName[n].Needs) Add(need);
        }
        Add(name);
        return [.. Files.Where(f => needed.Contains(f.Name))];
    }

    private static IEnumerable<CoreFile> ReadEmbedded()
    {
        var assembly = typeof(Core).Assembly;
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            yield return Read(resource[Prefix.Length..^".lsp".Length], reader.ReadToEnd());
        }
    }
}
