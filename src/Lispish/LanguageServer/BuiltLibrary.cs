using System.Collections.Concurrent;
using System.Text.Json;
using System.Xml.Linq;

namespace Lispish.LanguageServer;

/// <summary>
/// What the last build of a library tells of the names that its C# adds. Nothing is built, restored or loaded, as the
/// editor runs none of the user's code: the assemblies are read as metadata.
/// </summary>
internal static class BuiltLibrary
{
    private static readonly ConcurrentDictionary<string, (string Assembly, DateTime Written, ProjectLibraries Found)>
        Read = new();

    public static ProjectLibraries Of(Library library)
    {
        try
        {
            return LastBuild(library);
        }
        // A build or a clean may be taking the folders away as they are listed.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ProjectLibraries.Unbuilt;
        }
    }

    private static ProjectLibraries LastBuild(Library library)
    {
        if (LibraryCheck.Load(library.Csproj) is not { } project) return ProjectLibraries.Unbuilt;
        var file = Path.GetFileNameWithoutExtension(library.Csproj);
        var name = Literals(project, "AssemblyName").LastOrDefault() ?? file;
        var frameworks = Literals(project, "TargetFramework").Concat(Literals(project, "TargetFrameworks"))
            .SelectMany(list => list.Split(';', StringSplitOptions.TrimEntries)).ToArray();
        if (Latest(Outputs(library, file, name).ToArray(), frameworks) is not { } assembly)
            return ProjectLibraries.Unbuilt;
        var assets = AssetsFor(library, file, assembly);
        var written = Written(assembly, assets);
        if (Read.TryGetValue(library.Csproj, out var known) && known.Assembly == assembly && known.Written == written)
            return known.Found;
        var found = Names(assembly, name, assets);
        Read[library.Csproj] = (assembly, written, found);
        return found;
    }

    private static string AssetsFor(Library library, string project, string assembly)
    {
        var artifacts = Path.DirectorySeparatorChar + Path.Combine("artifacts", "bin", project) + Path.DirectorySeparatorChar;
        var at = assembly.LastIndexOf(artifacts, StringComparison.Ordinal);
        var obj = at < 0
            ? Path.Combine(library.Folder, "obj")
            : Path.Combine(assembly[..at], "artifacts", "obj", project);
        return Path.Combine(obj, "project.assets.json");
    }

    // When any of what is read was last written. A project referred to is copied beside the library's assembly when it
    // is rebuilt, which may leave that one as it was.
    private static DateTime Written(string assembly, string assets) =>
        Directory.GetFiles(Path.GetDirectoryName(assembly)!, "*.dll").Append(assets)
            .Max(File.GetLastWriteTimeUtc);

    private static IEnumerable<string> Literals(XDocument project, string property) =>
        LibraryCheck.Elements(project, property).Select(x => x.Value.Trim())
            .Where(value => value.Length > 0 && !value.Contains("$(", StringComparison.Ordinal));

    // In bin/<configuration>/<framework>, or in an artifacts folder here or above, as UseArtifactsOutput has it.
    private static IEnumerable<string> Outputs(Library library, string project, string name)
    {
        var folders = new List<string> { Path.Combine(library.Folder, "bin") };
        for (var at = library.Folder; at is not null; at = Path.GetDirectoryName(at))
        {
            folders.Add(Path.Combine(at, "artifacts", "bin", project));
            if (Path.Exists(Path.Combine(at, ".git"))) break;
        }

        return folders.Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, name + ".dll", SearchOption.AllDirectories));
    }

    // Of the frameworks that are built, the one that loading the package would choose, and its latest build. A folder
    // that is left from a framework no longer targeted is passed over.
    private static string? Latest(IReadOnlyList<string> assemblies, IReadOnlyList<string> frameworks)
    {
        var targeted = assemblies.Where(a => frameworks.Contains(FrameworkOf(a))).ToArray();
        return (targeted.Length > 0 ? targeted : assemblies)
            .OrderBy(a => Library.Rank(FrameworkOf(a)) ?? (-1, new Version()))
            .ThenBy(File.GetLastWriteTimeUtc)
            .LastOrDefault();
    }

    // An artifacts folder is named for the configuration and the framework, such as debug_net10.0.
    private static string FrameworkOf(string assembly) =>
        Path.GetFileName(Path.GetDirectoryName(assembly)!).Split('_')[^1];

    private static ProjectLibraries Names(string assembly, string name, string assets)
    {
        try
        {
            if (!File.Exists(assets)
                || BuiltReferences.Read(assets, FrameworkOf(assembly), Path.GetDirectoryName(assembly)!) is not { } needs)
                return ProjectLibraries.Unbuilt;
            var own = new PackageLibrary(name, "0.0.0", needs.Direct, new Dictionary<string, string>(),
                PackageLibrary.ExtensionsOf(assembly), null);
            var found = needs.All.ToDictionary(l => l.Id, StringComparer.OrdinalIgnoreCase);
            var closure = Packages.Closure(needs.Direct, found.GetValueOrDefault);
            return new ProjectLibraries(
                PackageScope.Empty.With([.. closure, own], [.. needs.Direct, name]), false, false);
        }
        // A build may be writing these as they are read, and what may not be loaded is for check to say.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException
                                      or JsonException or InvalidOperationException or KeyNotFoundException
                                      or PackageException)
        {
            return ProjectLibraries.Unbuilt;
        }
    }
}
