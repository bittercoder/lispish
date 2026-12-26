using System.Collections.Concurrent;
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
        if (LibraryCheck.Load(library.Csproj) is not { } project) return ProjectLibraries.Unbuilt;
        var file = Path.GetFileNameWithoutExtension(library.Csproj);
        var name = Literals(project, "AssemblyName").LastOrDefault() ?? file;
        var frameworks = Literals(project, "TargetFramework").Concat(Literals(project, "TargetFrameworks"))
            .SelectMany(list => list.Split(';', StringSplitOptions.TrimEntries)).ToArray();
        if (Latest(Outputs(library, file, name).ToArray(), frameworks) is not { } assembly)
            return ProjectLibraries.Unbuilt;
        var written = File.GetLastWriteTimeUtc(assembly);
        if (Read.TryGetValue(library.Csproj, out var known) && known.Assembly == assembly && known.Written == written)
            return known.Found;
        var found = Names(assembly, name);
        Read[library.Csproj] = (assembly, written, found);
        return found;
    }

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

    private static ProjectLibraries Names(string assembly, string name)
    {
        try
        {
            var own = new PackageLibrary(name, "0.0.0", [], new Dictionary<string, string>(),
                PackageLibrary.ExtensionsOf(assembly), null);
            return new ProjectLibraries(PackageScope.Empty.With([own], [name]), false, false);
        }
        // A build may be writing the file as it is read.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return ProjectLibraries.Unbuilt;
        }
    }
}
