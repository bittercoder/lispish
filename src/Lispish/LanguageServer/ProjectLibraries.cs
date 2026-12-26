using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Lispish.LanguageServer;

/// <summary>What the packages of a project give Lispish, as far as the language server knows it.</summary>
/// <param name="Direct">The listed packages.</param>
/// <param name="All">Those and what they depend on, by id.</param>
/// <param name="NotRestored">Whether the project lists packages that have not been restored, so nothing is known.</param>
/// <param name="ExtensionsKnown">Whether the evaluator that is asked for names has the extensions.</param>
internal sealed record ProjectLibraries(
    IReadOnlyList<PackageLibrary> Direct, IReadOnlyDictionary<string, PackageLibrary> All, bool NotRestored,
    bool ExtensionsKnown)
{
    private static readonly ConcurrentDictionary<string, (DateTime Project, DateTime Restored, ProjectLibraries? Found)>
        Restored = new();

    private static ProjectLibraries Nothing(bool notRestored) =>
        new([], new Dictionary<string, PackageLibrary>(), notRestored, false);

    /// <summary>Those of a project whose packages have been loaded to run it.</summary>
    public static ProjectLibraries Loaded(Project project)
    {
        var all = Packages.Closure(project.Listed.Select(p => p.Id));
        return new ProjectLibraries(
            [.. all.Where(l => project.Listed.Any(p => p.Id.Equals(l.Id, StringComparison.OrdinalIgnoreCase)))],
            all.ToDictionary(l => l.Id, StringComparer.OrdinalIgnoreCase), false, true);
    }

    /// <summary>
    /// Those of the project that a folder is in, read from what lispish restore put in it, with nothing restored or
    /// loaded. Null if there is no project.
    /// </summary>
    public static ProjectLibraries? OfFolder(string folder)
    {
        if (Project.FindAbove(folder) is not { } file) return null;
        var written = (File.GetLastWriteTimeUtc(file), File.GetLastWriteTimeUtc(
            Path.Combine(Path.GetDirectoryName(file)!, Restore.FolderName, "restored.json")));
        if (Restored.TryGetValue(file, out var known) && (known.Project, known.Restored) == written) return known.Found;
        var found = Read(file);
        Restored[file] = (written.Item1, written.Item2, found);
        return found;
    }

    private static ProjectLibraries? Read(string file)
    {
        try
        {
            var project = Project.Read(file, needsMain: false);
            if (project.Packages.Count == 0) return Nothing(false);
            if (Restore.Find(project).Main is not { } main) return Nothing(true);
            var found = Packages.ReadRestored(main);
            var listed = project.Listed.Select(p => found.GetValueOrDefault(p.Id)).OfType<PackageLibrary>().ToList();
            return new ProjectLibraries(listed, found, false, false);
        }
        // A project that is wrong, or a package that may not be used, is said by check and by running it.
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException
                                      or System.Text.Json.JsonException or BadImageFormatException)
        {
            return null;
        }
    }

    /// <summary>Whether a listed package or one it depends on has an extension, which adds names when it is used.</summary>
    public bool HasExtensions => All.Values.Any(l => l.Extensions.Count > 0);

    /// <summary>
    /// The file of a package as a file on disk, for an editor to open. The whole package is written there, so that what
    /// one file requires is beside it.
    /// </summary>
    public static string Materialize(string path)
    {
        var (id, version, file) = PackagePath.Split(path);
        var text = PackagePath.Read(path)!;
        // Named by what is in it, so that a package that is rebuilt under one version is not mistaken for the old one.
        var folder = Path.Combine(Packages.Cache(), "sources",
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16], id, version);
        var written = Path.GetFullPath(file, folder);
        foreach (var other in PackagePath.FilesOf(id, version))
        {
            var target = Path.GetFullPath(PackagePath.Split(other).File, folder);
            if (File.Exists(target)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, PackagePath.Read(other));
        }

        return written;
    }
}
