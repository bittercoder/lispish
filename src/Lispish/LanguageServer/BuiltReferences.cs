using System.Text.Json;

namespace Lispish.LanguageServer;

/// <summary>What a library refers to, read from the project.assets.json that restoring it for its build wrote.</summary>
/// <param name="All">Every package and project that the build resolved.</param>
/// <param name="Direct">The ids of those that the .csproj names.</param>
internal sealed record BuiltReferences(IReadOnlyList<PackageLibrary> All, IReadOnlyList<string> Direct)
{
    private const string Abstractions = "lispish.abstractions";

    /// <summary>Null where one of them is not on disk any more.</summary>
    /// <param name="assets">The project.assets.json.</param>
    /// <param name="framework">The framework of the build, such as net10.0.</param>
    /// <param name="beside">The folder of the build, which holds the assemblies of the projects referred to.</param>
    public static BuiltReferences? Read(string assets, string framework, string beside)
    {
        using var read = JsonDocument.Parse(File.ReadAllBytes(assets));
        var root = read.RootElement;
        var targets = root.GetProperty("targets").EnumerateObject()
            .Where(t => !t.Name.Contains('/')).ToArray();
        var target = targets.FirstOrDefault(t => t.Name == framework) is { Value.ValueKind: JsonValueKind.Object } same
            ? same
            : targets[0];
        var folders = root.GetProperty("packageFolders").EnumerateObject().Select(f => f.Name).ToArray();

        var all = new List<PackageLibrary>();
        foreach (var entry in target.Value.EnumerateObject())
        {
            var slash = entry.Name.IndexOf('/');
            var (id, version) = (entry.Name[..slash], entry.Name[(slash + 1)..]);
            if (id.Equals(Abstractions, StringComparison.OrdinalIgnoreCase)) continue;
            var isProject = entry.Value.GetProperty("type").GetString() == "project";
            var assemblies = new List<string>();
            foreach (var asset in Properties(entry.Value, "runtime").Where(a => !a.EndsWith("_._", StringComparison.Ordinal)))
            {
                var found = isProject
                    ? Path.Combine(beside, Path.GetFileName(asset))
                    : folders.Select(folder => Path.Combine(
                            folder, root.GetProperty("libraries").GetProperty(entry.Name).GetProperty("path").GetString()!,
                            asset))
                        .FirstOrDefault(File.Exists);
                if (found is null || !File.Exists(found)) return null;
                assemblies.Add(found);
            }

            all.Add(PackageLibrary.Read(id, version, [.. Properties(entry.Value, "dependencies")], assemblies));
        }

        // Each is written as the id and then the versions that will do.
        var direct = root.GetProperty("projectFileDependencyGroups").GetProperty(target.Name).EnumerateArray()
            .Select(d => d.GetString()!.Split(' ')[0])
            .Where(id => !id.Equals(Abstractions, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return new BuiltReferences(all, direct);
    }

    private static IEnumerable<string> Properties(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var held) ? held.EnumerateObject().Select(p => p.Name) : [];
}
