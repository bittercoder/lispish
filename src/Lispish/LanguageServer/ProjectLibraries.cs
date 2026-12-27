using System.Collections.Concurrent;

namespace Lispish.LanguageServer;

/// <summary>What the packages of a project give Lispish, as far as the language server knows it.</summary>
/// <param name="NotRestored">Whether the project lists packages that have not been restored, so nothing is known.</param>
/// <param name="ExtensionsKnown">Whether the evaluator that is asked for names has the extensions.</param>
internal sealed record ProjectLibraries(PackageScope Scope, bool NotRestored, bool ExtensionsKnown)
{
    // A library with no build to read. Its C# may add any name.
    public static readonly ProjectLibraries Unbuilt =
        new(PackageScope.Empty, false, false) { NamesAreUnknown = true, NeedsBuild = true };

    // One that has been built, though not where the build can be found, so building it again would tell no more.
    public static readonly ProjectLibraries Unidentified =
        new(PackageScope.Empty, false, false) { NamesAreUnknown = true };

    public bool NamesAreUnknown { get; private init; }

    private bool NeedsBuild { get; init; }

    // What a warning about a module that is not found adds, or nothing. NeedsBuild is only ever said in an editor, as
    // lispish check builds a library.
    public string HowToGetModules =>
        NotRestored ? "; lispish restore gets the modules of the project's packages"
        : NeedsBuild ? "; dotnet build gets the modules of what the library refers to"
        : "";

    private static readonly ConcurrentDictionary<string, (DateTime Project, DateTime Restored, ProjectLibraries? Found)>
        Restored = new();

    /// <summary>Those of a project whose packages have been loaded to run it.</summary>
    public static ProjectLibraries Loaded(Project project) => Loaded([.. project.Listed.Select(p => p.Id)]);

    /// <summary>Those of packages that have been loaded, by id.</summary>
    public static ProjectLibraries Loaded(IReadOnlyList<string> ids) =>
        new(PackageScope.Empty.With(Packages.Closure(ids), ids), false, true);

    /// <summary>
    /// Those of the project that a folder is in, read from what lispish restore put in it, with nothing restored or
    /// loaded. Null if there is no project.
    /// </summary>
    public static ProjectLibraries? OfFolder(string folder)
    {
        if (Project.FindAbove(folder) is not { } file) return null;
        var written = File.GetLastWriteTimeUtc(file);
        if (Restored.TryGetValue(file, out var known) && known.Project == written
            && known.Restored == NoteWritten(file))
            return known.Found;
        var found = Read(file);
        Restored[file] = (written, NoteWritten(file), found);
        return found;
    }

    private static DateTime NoteWritten(string project)
    {
        try
        {
            return File.GetLastWriteTimeUtc(Restore.NoteFile(Project.Read(project, needsMain: false)));
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    private static ProjectLibraries? Read(string file)
    {
        try
        {
            var project = Project.Read(file, needsMain: false);
            if (project.Packages.Count == 0) return new ProjectLibraries(PackageScope.Empty, false, false);
            if (Restore.Find(project).Main is not { } main)
                return new ProjectLibraries(PackageScope.Empty, true, false);
            var found = Packages.ReadRestored(main);
            var ids = project.Listed.Select(p => p.Id).ToArray();
            var closure = Packages.Closure(ids, found.GetValueOrDefault);
            return new ProjectLibraries(PackageScope.Empty.With(closure, ids), false, false);
        }
        // A project that is wrong, or a package that may not be used, is said by check and by running it.
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException
                                      or System.Text.Json.JsonException or BadImageFormatException)
        {
            return null;
        }
    }

    private IEnumerable<PackageExtension> Extensions => Scope.All.SelectMany(l => l.Extensions);

    /// <summary>The names that the extensions are said to add, where they have not been run to see.</summary>
    public IEnumerable<string> ListedNames => Extensions.SelectMany(e => e.Adds);

    /// <summary>
    /// Whether any name at all may be defined: an extension that has not been run lists none, or a library has no build
    /// to read them from.
    /// </summary>
    public bool HasUnknownNames => NamesAreUnknown || !ExtensionsKnown && Extensions.Any(e => e.Adds.Count == 0);
}
