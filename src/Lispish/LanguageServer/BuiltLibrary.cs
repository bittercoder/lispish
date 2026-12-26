using System.Collections.Concurrent;

namespace Lispish.LanguageServer;

/// <summary>
/// What the last build of a library tells of the names that its C# adds. Nothing is built, restored or loaded, as the
/// editor runs none of the user's code: the assemblies are read as metadata.
/// </summary>
internal static class BuiltLibrary
{
    private static readonly ConcurrentDictionary<string, (DateTime Written, ProjectLibraries Found)> Read = new();

    public static ProjectLibraries Of(Library library)
    {
        var name = Path.GetFileNameWithoutExtension(library.Csproj);
        var assembly = Outputs(library, name).MaxBy(File.GetLastWriteTimeUtc);
        if (assembly is null) return ProjectLibraries.Unbuilt;
        var written = File.GetLastWriteTimeUtc(assembly);
        if (Read.TryGetValue(library.Csproj, out var known) && known.Written == written) return known.Found;
        var found = Names(assembly, name);
        Read[library.Csproj] = (written, found);
        return found;
    }

    private static IEnumerable<string> Outputs(Library library, string name)
    {
        var bin = Path.Combine(library.Folder, "bin");
        return Directory.Exists(bin) ? Directory.EnumerateFiles(bin, name + ".dll", SearchOption.AllDirectories) : [];
    }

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
