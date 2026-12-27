using System.Text.Json;
using System.Xml.Linq;

namespace Lispish.LanguageServer;

/// <summary>
/// Reads the names that a library's C# adds from its last build. The editor does not run the user's code, so nothing is
/// built, restored or loaded, and the assemblies are read as metadata.
/// </summary>
internal static class BuiltLibrary
{
    private sealed record Output(string Assembly, string Intermediate, string Framework);

    public static ProjectLibraries Read(Library library, Stamp read)
    {
        try
        {
            return LastBuild(library, read);
        }
        // A build or a clean may be writing or deleting these files now.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException
                                      or JsonException or InvalidOperationException or KeyNotFoundException
                                      or PackageException)
        {
            return ProjectLibraries.Unbuilt;
        }
    }

    private static ProjectLibraries LastBuild(Library library, Stamp read)
    {
        var frameworks = library.ReadBy().Select(file => LibraryCheck.Load(read.Add(file))).OfType<XDocument>()
            .SelectMany(project => LibraryCheck.Elements(project, "TargetFramework")
                .Concat(LibraryCheck.Elements(project, "TargetFrameworks")))
            .SelectMany(x => x.Value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Where(x => !x.Contains("$(", StringComparison.Ordinal))
            .Distinct().ToArray();
        if (Latest(Outputs(library, read).ToArray(), frameworks) is not { } latest)
            return HasAssemblies(library) ? ProjectLibraries.Unidentified : ProjectLibraries.Unbuilt;

        var beside = Path.GetDirectoryName(latest.Assembly)!;
        // A project referred to is copied here when it is rebuilt, which may leave the library's assembly as it was.
        foreach (var assembly in Directory.GetFiles(beside, "*.dll")) read.Add(assembly);
        if (BuiltReferences.Read(
                read.Add(Path.Combine(latest.Intermediate, "project.assets.json")), latest.Framework, beside, read)
            is not { } references)
            return ProjectLibraries.Unbuilt;

        var name = Path.GetFileNameWithoutExtension(latest.Assembly);
        var own = new PackageLibrary(name, "0.0.0", references.Direct, new Dictionary<string, string>(),
            PackageLibrary.ExtensionsOf(latest.Assembly), null);
        var closure = Packages.Closure(references.Direct, references.ById.GetValueOrDefault);
        return new ProjectLibraries(
            PackageScope.Empty.With([.. closure, own], [.. references.Direct, name]), false, false);
    }

    // MSBuild lists what each build wrote in <name>.csproj.FileListAbsolute.txt, in the intermediate folder. The list
    // gives the assembly's name and path however the project's properties set them.
    private static IEnumerable<Output> Outputs(Library library, Stamp read)
    {
        var separator = Path.DirectorySeparatorChar;
        var listName = Path.GetFileName(library.Csproj) + ".FileListAbsolute.txt";
        foreach (var (intermediate, root) in IntermediateFolders(library))
        foreach (var folder in Within(read.Add(intermediate)))
        {
            var list = read.Add(Path.Combine(read.Add(folder), listName));
            if (!File.Exists(list)) continue;

            // As MSBuild may spell the path to the folder differently, such as through a link, its end is matched.
            var here = separator + Path.GetRelativePath(root, folder) + separator;
            var written = File.ReadAllLines(list)
                .Where(line => line.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToArray();
            var names = written
                .Where(line => (Path.GetDirectoryName(line) + separator)
                    .EndsWith(here, StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var line in written.Where(line => !line.Contains(here, StringComparison.OrdinalIgnoreCase)
                                                       && names.Contains(Path.GetFileName(line))))
                if (File.Exists(read.Add(line)))
                    yield return new Output(line, intermediate, Path.GetFileName(folder).Split('_')[^1]);
        }
    }

    // obj, and the folder for this project in each artifacts folder here or above, as UseArtifactsOutput has it.
    private static IEnumerable<(string Intermediate, string Root)> IntermediateFolders(Library library)
    {
        yield return (Path.Combine(library.Folder, "obj"), library.Folder);
        var project = Path.GetFileNameWithoutExtension(library.Csproj);
        for (var at = library.Folder; at is not null; at = Path.GetDirectoryName(at))
        {
            yield return (Path.Combine(at, "artifacts", "obj", project), at);
            if (Path.Exists(Path.Combine(at, ".git"))) yield break;
        }
    }

    // A folder and the two levels under it, such as obj/Debug/net10.0.
    private static IEnumerable<string> Within(string folder) =>
        !Directory.Exists(folder)
            ? []
            : Directory.GetDirectories(folder).SelectMany(sub => Directory.GetDirectories(sub).Prepend(sub))
                .Prepend(folder);

    // Whether something has been built, though no list says what of it is the library's.
    private static bool HasAssemblies(Library library) =>
        Within(Path.Combine(library.Folder, "bin")).Any(folder => Directory.EnumerateFiles(folder, "*.dll").Any());

    // Of the frameworks that are built, the one that loading the package would choose, and its latest build. A build
    // left from a framework no longer targeted is passed over.
    private static Output? Latest(IReadOnlyList<Output> outputs, IReadOnlyList<string> frameworks)
    {
        // A folder such as artifacts' debug names no framework, as the project has only one.
        var named = outputs.Select(o => Library.Rank(o.Framework) is null && frameworks is [var only]
            ? o with { Framework = only }
            : o).ToArray();
        var targeted = named.Where(o => frameworks.Contains(o.Framework)).ToArray();
        return (targeted.Length > 0 ? targeted : named)
            .OrderBy(o => Library.Rank(o.Framework) ?? (-1, new Version()))
            .ThenBy(o => File.GetLastWriteTimeUtc(o.Assembly))
            .LastOrDefault();
    }
}
