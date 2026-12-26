namespace Lispish;

/// <summary>
/// Which packages' modules code can require, at run time and in the editor. The program's own code sees the packages
/// that are listed, and code in a package sees that package and what it depends on. Immutable.
/// </summary>
internal sealed class PackageScope
{
    public static readonly PackageScope Empty = new(
        new Dictionary<string, PackageLibrary>(StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, PackageLibrary>(StringComparer.OrdinalIgnoreCase));

    private readonly Dictionary<string, PackageLibrary> _listed, _all;

    private PackageScope(Dictionary<string, PackageLibrary> listed, Dictionary<string, PackageLibrary> all) =>
        (_listed, _all) = (listed, all);

    /// <summary>The listed packages and all that they depend on.</summary>
    public IReadOnlyCollection<PackageLibrary> All => _all.Values;

    /// <summary>This and more packages.</summary>
    /// <param name="closure">What is listed and all that it depends on.</param>
    /// <param name="listed">The ids of those that are listed.</param>
    /// <exception cref="PackageException">Two listed packages have a module of one name.</exception>
    public PackageScope With(IReadOnlyList<PackageLibrary> closure, IReadOnlyList<string> listed)
    {
        var direct = new Dictionary<string, PackageLibrary>(_listed, StringComparer.OrdinalIgnoreCase);
        var all = new Dictionary<string, PackageLibrary>(_all, StringComparer.OrdinalIgnoreCase);
        foreach (var library in closure)
        {
            all[library.Id] = library;
            if (!listed.Contains(library.Id, StringComparer.OrdinalIgnoreCase) || direct.ContainsKey(library.Id))
                continue;
            foreach (var module in library.Modules)
                if (direct.Values.FirstOrDefault(other => other.ModuleFile(module) is not null) is { } other)
                    throw new PackageException($"{other.Named} and {library.Named} both have the module {module}")
                    {
                        Hint = "List only one of them."
                    };
            direct[library.Id] = library;
        }

        return new PackageScope(direct, all);
    }

    /// <summary>The path of the file of a module, for code at a path, or null if it sees no such module.</summary>
    /// <param name="from">Where the code that requires it is.</param>
    public string? Resolve(string module, string? from)
    {
        var seen = PackagePath.Is(from) ? SeenBy(PackagePath.Split(from!).Id) : _listed.Values;
        return seen.Select(library => library.ModuleFile(module)).FirstOrDefault(file => file is not null);
    }

    // A package and then what it depends on, the nearest first, so that its own module is the one it gets.
    private IEnumerable<PackageLibrary> SeenBy(string id)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id };
        var next = new Queue<string>([id]);
        while (next.TryDequeue(out var at))
        {
            if (_all.GetValueOrDefault(at) is not { } library) continue;
            yield return library;
            foreach (var needed in library.DependsOn)
                if (seen.Add(needed)) next.Enqueue(needed);
        }
    }

    /// <summary>Whether a package's path is of a file that code at a path may require.</summary>
    public bool Has(string path, string? from)
    {
        var (id, version, file) = PackagePath.Split(path);
        var seen = PackagePath.Is(from) ? SeenBy(PackagePath.Split(from!).Id) : _all.Values;
        return seen.Any(l => l.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && l.Version == version
            && l.Files.ContainsKey(file));
    }

    /// <summary>A package that is only depended on and has a module, so that the program could list it.</summary>
    public PackageLibrary? Unlisted(string module) => _all.Values.FirstOrDefault(l => l.ModuleFile(module) is not null);
}
