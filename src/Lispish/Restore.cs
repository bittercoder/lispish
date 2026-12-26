using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lispish;

/// <summary>
/// What <c>lispish restore</c> leaves in a project, and what a run takes from it: a lock file beside project.lsp, which
/// NuGet writes and keeps to, and a folder of the assemblies for every platform, with a note of what they were made
/// from. Running from them needs no .NET SDK and no network.
/// </summary>
internal static class Restore
{
    public const string LockName = "lispish.lock.json";

    /// <summary>The folder, from the one that holds project.lsp.</summary>
    public const string FolderName = ".lispish/packages";

    private const string Note = "restored.json";

    private sealed record Made(string Framework, Dictionary<string, string> Packages, string Lock);

    /// <summary>The lock file of a project, whether or not it exists.</summary>
    public static string LockFile(Project project) => Path.Combine(project.Folder, LockName);

    private static string Folder(Project project) => Path.Combine(project.Folder, FolderName);

    /// <summary>The note of what a project's folder was restored from, whether or not it exists.</summary>
    public static string NoteFile(Project project) => Path.Combine(Folder(project), Note);

    /// <summary>Runs <c>lispish restore</c> and returns the exit code.</summary>
    public static int Run(string path, bool locked, TextWriter output, TextWriter errors, bool color = false)
    {
        try
        {
            if (Project.Find(path) is not { } file) throw NoProject(path);
            var project = Project.Read(file, needsMain: false);
            project.RequireRuntime();
            var count = project.Restore(locked);
            output.WriteLine(count == 0
                ? "The project lists no packages, so there is nothing to restore."
                : locked
                    // With --locked nothing is written, and the file is what they were held to.
                    ? $"Restored {Suggest.Plural(count, "package")} into {FolderName}, as {LockName} lists "
                      + $"{(count == 1 ? "it" : "them")}."
                    : $"Restored {Suggest.Plural(count, "package")} into {FolderName}, and locked "
                      + $"{(count == 1 ? "it" : "them")} in {LockName}.");
            return 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    private static EvalException NoProject(string path) =>
        EvalException.CommandLine($"restore: there is no {Project.FileName} at {path}", "No project to restore",
            "Run lispish restore in the folder of a project, or name that folder.",
            said: $"Looked for {Project.FileName} at: {path}");

    /// <summary>
    /// Restores a project's packages into its folder, and returns how many the lock file holds, with those that others
    /// depend on. A project that lists none has both removed.
    /// </summary>
    public static int Write(Project project, bool locked)
    {
        var folder = Folder(project);
        var lockFile = LockFile(project);
        if (project.Packages.Count == 0)
        {
            File.Delete(lockFile);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            return 0;
        }

        // NuGet writes the lock file before the packages can be read, and what is refused must not stay pinned.
        var pinned = File.Exists(lockFile) ? File.ReadAllBytes(lockFile) : null;
        var made = false;
        try
        {
            Fill(project, folder, lockFile, locked);
            made = true;
        }
        finally
        {
            if (!made) PutBack(lockFile, pinned);
        }

        return Count(lockFile);
    }

    private static void PutBack(string file, byte[]? was)
    {
        if (was is null) File.Delete(file);
        else File.WriteAllBytes(file, was);
    }

    private static void Fill(Project project, string folder, string lockFile, bool locked) =>
        Packages.Publish(project.Listed, project.Folder, lockFile, locked, built =>
        {
            // Filled beside the folder and then put in its place, so that what is there is always whole.
            var made = folder + ".new";
            var old = folder + ".old";
            foreach (var left in new[] { made, old })
                if (Directory.Exists(left)) Directory.Delete(left, recursive: true);
            // Without symbols, and the settings that name where packages are kept on the machine that built them.
            Folders.Copy(built, made, name => !name.EndsWith(".pdb", StringComparison.Ordinal)
                                              && !name.EndsWith(".runtimeconfig.dev.json", StringComparison.Ordinal));
            // A package that gives Lispish what it may not is refused here, rather than where the program is run.
            Packages.ReadRestored(Path.Combine(made, Packages.MainAssembly));
            File.WriteAllText(Path.Combine(made, Note), JsonSerializer.Serialize(
                new Made(Packages.Framework, project.Listed.ToDictionary(p => p.Id, p => p.Version), Hash(lockFile))));
            Replace(folder, made, old);
        });

    private static void Replace(string folder, string made, string old)
    {
        try
        {
            Folders.Replace(folder, made, old);
        }
        // As Windows does where the assemblies are loaded.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PackageException($"{FolderName} could not be replaced: {e.Message}", e)
            {
                Hint = "Stop any program that is running from it, and run lispish restore again."
            };
        }
    }

    /// <summary>
    /// The assembly to load a project's restored packages from, or why what is there cannot be used.
    /// </summary>
    public static (string? Main, string? Stale) Find(Project project)
    {
        var folder = Folder(project);
        var main = Path.Combine(folder, Packages.MainAssembly);
        Made? made = null;
        try
        {
            made = JsonSerializer.Deserialize<Made>(File.ReadAllText(NoteFile(project)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        if (made is not { Framework: not null, Packages: not null, Lock: not null } || !File.Exists(main))
            return (null, "the packages have not been restored");
        if (made.Framework != Packages.Framework)
            return (null, $"the packages were restored for {made.Framework}, and this is {Packages.Framework}");

        var listed = project.Listed;
        var before = new Dictionary<string, string>(made.Packages, StringComparer.OrdinalIgnoreCase);
        if (listed.Count != before.Count
            || listed.Any(p => !before.TryGetValue(p.Id, out var version) || version != p.Version))
            return (null, ":packages has changed since they were restored");

        var lockFile = LockFile(project);
        if (!File.Exists(lockFile)) return (null, $"{LockName} is missing");
        return Hash(lockFile) == made.Lock ? (main, null) : (null, $"{LockName} has changed since they were restored");
    }

    /// <summary>The frameworks that a lock file was made for.</summary>
    public static IReadOnlyList<string> LockedFor(string lockFile)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(lockFile));
        return [.. document.RootElement.GetProperty("dependencies").EnumerateObject().Select(target => target.Name)];
    }

    // How many packages a lock file holds, those listed and those they depend on.
    private static int Count(string lockFile)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(lockFile));
        return document.RootElement.GetProperty("dependencies").EnumerateObject()
            .SelectMany(target => target.Value.EnumerateObject()).Select(package => package.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    // Line endings aside, which git may change as it checks a file out.
    private static string Hash(string file) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(File.ReadAllText(file).ReplaceLineEndings("\n"))));
}
