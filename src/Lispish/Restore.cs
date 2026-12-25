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
    public static string LockFile(Project project) => Path.Combine(Path.GetDirectoryName(project.File)!, LockName);

    private static string Folder(Project project) => Path.Combine(Path.GetDirectoryName(project.File)!, FolderName);

    /// <summary>Runs <c>lispish restore</c> and returns the exit code.</summary>
    public static int Run(string path, bool locked, TextWriter output, TextWriter errors, bool color = false)
    {
        if (Project.Find(path) is not { } file)
        {
            errors.WriteLine($"error: There is no {Project.FileName} at {path}. "
                + "Run lispish restore in the folder of a project, or name that folder.");
            return 1;
        }

        try
        {
            var project = Project.Read(file);
            project.RequireRuntime();
            var count = project.Restore(locked);
            output.WriteLine(count == 0
                ? "The project lists no packages, so there is nothing to restore."
                : $"Restored {count} package{(count == 1 ? "" : "s")} into {FolderName}, and locked "
                  + $"{(count == 1 ? "it" : "them")} in {LockName}.");
            return 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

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

        Packages.Publish(Listed(project), Path.GetDirectoryName(project.File)!, lockFile, locked, built =>
        {
            // Filled beside the folder and then put in its place, so that what is there is always whole.
            var made = folder + ".new";
            var old = folder + ".old";
            foreach (var left in new[] { made, old })
                if (Directory.Exists(left)) Directory.Delete(left, recursive: true);
            Copy(built, made);
            File.WriteAllText(Path.Combine(made, Note), JsonSerializer.Serialize(
                new Made(Packages.Framework, Listed(project).ToDictionary(p => p.Id, p => p.Version), Hash(lockFile))));
            if (Directory.Exists(folder)) Directory.Move(folder, old);
            Directory.Move(made, folder);
            if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
        });
        return Resolved(lockFile).Count;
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
            made = JsonSerializer.Deserialize<Made>(File.ReadAllText(Path.Combine(folder, Note)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        if (made is not { Framework: not null, Packages: not null, Lock: not null } || !File.Exists(main))
            return (null, "the packages have not been restored");
        if (made.Framework != Packages.Framework)
            return (null, $"the packages were restored for {made.Framework}, and this is {Packages.Framework}");

        var listed = Listed(project).ToArray();
        var before = new Dictionary<string, string>(made.Packages, StringComparer.OrdinalIgnoreCase);
        if (listed.Length != before.Count
            || listed.Any(p => !before.TryGetValue(p.Id, out var version) || version != p.Version))
            return (null, ":packages has changed since they were restored");

        var lockFile = LockFile(project);
        if (!File.Exists(lockFile)) return (null, $"{LockName} is missing");
        return Hash(lockFile) == made.Lock ? (main, null) : (null, $"{LockName} has changed since they were restored");
    }

    /// <summary>The version of every package in a lock file, those listed and those they depend on.</summary>
    public static IReadOnlyDictionary<string, string> Resolved(string lockFile)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(File.ReadAllText(lockFile));
        foreach (var target in document.RootElement.GetProperty("dependencies").EnumerateObject())
        foreach (var package in target.Value.EnumerateObject())
            if (package.Value.TryGetProperty("resolved", out var version))
                found[package.Name] = version.GetString()!;
        return found;
    }

    public static IReadOnlyList<(string Id, string Version)> Listed(Project project) =>
        [.. project.Packages.Select(p => (p.Id.Value, p.Version.Value))];

    // Line endings aside, which git may change as it checks a file out.
    private static string Hash(string file) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(File.ReadAllText(file).ReplaceLineEndings("\n"))));

    // The folders are made as any other is, and not as a temporary one, which only its owner could read.
    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            // Symbols, and the settings that name where packages are kept on the machine that built them.
            var name = Path.GetFileName(file);
            if (!name.EndsWith(".pdb", StringComparison.Ordinal) && !name.EndsWith(".runtimeconfig.dev.json", StringComparison.Ordinal))
                File.Copy(file, Path.Combine(to, name));
        }
        foreach (var inner in Directory.GetDirectories(from)) Copy(inner, Path.Combine(to, Path.GetFileName(inner)));
    }
}
