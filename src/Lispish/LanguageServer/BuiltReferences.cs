using System.Collections.Concurrent;
using System.Text.Json;

namespace Lispish.LanguageServer;

// What a library refers to, from the project.assets.json that restoring it wrote. Direct has the ids that the .csproj
// names.
internal sealed record BuiltReferences(
    IReadOnlyDictionary<string, PackageLibrary> ById, IReadOnlyList<string> Direct)
{
    // Keyed by when the assemblies were written too, so that a package is read again only if it has changed.
    private static readonly ConcurrentDictionary<string, PackageLibrary> Packaged = new();

    // Null where an assembly of one of them is not on disk. Those of projects referred to are beside the library's.
    public static BuiltReferences? Read(string assets, string framework, string beside, Stamp read)
    {
        using var parsed = JsonDocument.Parse(File.ReadAllBytes(assets));
        var root = parsed.RootElement;
        var targets = root.GetProperty("targets").EnumerateObject()
            .Where(t => !t.Name.Contains('/')).ToArray();
        var target = targets.FirstOrDefault(t => t.Name == framework) is { Value.ValueKind: JsonValueKind.Object } same
            ? same
            : targets[0];
        var folders = root.GetProperty("packageFolders").EnumerateObject().Select(f => f.Name).ToArray();

        var all = new Dictionary<string, PackageLibrary>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in target.Value.EnumerateObject())
        {
            var slash = entry.Name.IndexOf('/');
            var (id, version) = (entry.Name[..slash], entry.Name[(slash + 1)..]);
            if (Packages.IsAbstractions(id)) continue;
            var isProject = entry.Value.GetProperty("type").GetString() == "project";
            var inPackages = isProject
                ? ""
                : root.GetProperty("libraries").GetProperty(entry.Name).GetProperty("path").GetString()!;
            var assemblies = new List<string>();
            var runtime = Properties(entry.Value, "runtime").Where(a => !a.EndsWith("_._", StringComparison.Ordinal));
            foreach (var asset in runtime)
            {
                var found = isProject
                    ? Path.Combine(beside, Path.GetFileName(asset))
                    : folders.Select(folder => Path.Combine(folder, inPackages, asset)).FirstOrDefault(File.Exists);
                if (found is null || !File.Exists(found)) return null;
                assemblies.Add(read.Add(found));
            }

            var key = string.Join('|', assemblies.Select(a => $"{a}@{File.GetLastWriteTimeUtc(a).Ticks}")
                .Prepend(entry.Name));
            all[id] = Packaged.GetOrAdd(key,
                _ => PackageLibrary.Read(id, version, [.. Properties(entry.Value, "dependencies")], assemblies));
        }

        // Each is written as the id and then the versions that will do.
        var direct = root.GetProperty("projectFileDependencyGroups").GetProperty(target.Name).EnumerateArray()
            .Select(d => d.GetString()!.Split(' ')[0])
            .Where(id => !Packages.IsAbstractions(id))
            .ToArray();
        return new BuiltReferences(all, direct);
    }

    private static IEnumerable<string> Properties(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var held) ? held.EnumerateObject().Select(p => p.Name) : [];
}
