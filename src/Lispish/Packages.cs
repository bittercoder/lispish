using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Lispish;

/// <summary>
/// Loads NuGet packages. As in a .csproj, the references are restored together, by the .NET SDK, so versions and
/// dependencies are chosen and nuget.config is read just as for a C# project: a project listing them is built, and what
/// it puts in its output folder is loaded. Assemblies cannot be unloaded, so this is shared by the whole process.
/// </summary>
internal static class Packages
{
    /// <summary>What to say of a version that <see cref="IsVersion"/> refuses.</summary>
    public const string VersionHint = "Write a version as NuGet has it, such as \"13.0.3\".";

    /// <summary>
    /// Whether this could be a version: every one has a digit, or is a * that stands for any. NuGet says nothing of use
    /// about one that is neither.
    /// </summary>
    public static bool IsVersion(string written) => written.Any(c => char.IsAsciiDigit(c) || c == '*');

    // What to do about a failure that is in what was asked for.
    private const string CheckHint = "Check each id and version, and that nuget.config names the source that has them.";

    private static readonly Lock Loading = new();
    private static readonly Dictionary<string, string> References = new(StringComparer.OrdinalIgnoreCase);
    // The version of every package that has put something into the process, asked for or depended on.
    private static readonly Dictionary<string, string> Loaded = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<AssemblyDependencyResolver> Resolvers = [];

    static Packages()
    {
        AssemblyLoadContext.Default.Resolving += (context, name) =>
            Resolve(r => r.ResolveAssemblyToPath(name)) is { } path ? context.LoadFromAssemblyPath(path) : null;
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) =>
            Resolve(r => r.ResolveUnmanagedDllToPath(name)) is { } path
            && System.Runtime.InteropServices.NativeLibrary.TryLoad(path, out var library) ? library : 0;
    }

    private static string? Resolve(Func<AssemblyDependencyResolver, string?> find)
    {
        lock (Loading) return Enumerable.Reverse(Resolvers).Select(find).FirstOrDefault(path => path is not null);
    }

    /// <summary>Loads a package and its dependencies.</summary>
    /// <param name="folder">Where nuget.config is looked for, from here upwards.</param>
    public static void Add(string id, string version, string folder) => Add([(id, version)], folder);

    /// <summary>
    /// Loads several packages and their dependencies, restored together so that their versions are chosen together.
    /// </summary>
    /// <param name="folder">Where nuget.config is looked for, from here upwards.</param>
    public static void Add(IReadOnlyList<(string Id, string Version)> packages, string folder)
    {
        lock (Loading)
        {
            var wanted = new SortedDictionary<string, string>(References, StringComparer.OrdinalIgnoreCase);
            var added = new List<(string Id, string Version)>();
            foreach (var (id, version) in packages)
            {
                if (wanted.TryGetValue(id, out var existing))
                {
                    if (Normalised(existing) == Normalised(version)) continue;
                    throw new PackageException($"{id} {existing} is already loaded, so {version} cannot be")
                    {
                        Hint = $"A program can load one version of a package. Ask for {id} {existing} instead."
                    };
                }

                wanted[id] = version;
                added.Add((id, version));
            }

            if (added.Count == 0) return;
            try
            {
                Load(Build(wanted, folder));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                          or BadImageFormatException or JsonException)
            {
                throw new PackageException(e.Message, e);
            }

            foreach (var (id, version) in added) References[id] = version;
        }
    }

    // 1.0, 1.0.0 and 1.0.0.0 are one version to NuGet, as are two that differ only after a +.
    private static string Normalised(string version)
    {
        var plain = version.Split('+')[0].ToLowerInvariant();
        var dash = plain.IndexOf('-');
        var (numbers, label) = dash < 0 ? (plain, "") : (plain[..dash], plain[dash..]);
        return System.Version.TryParse(numbers.Contains('.') ? numbers : numbers + ".0", out var parsed)
            ? $"{parsed.Major}.{parsed.Minor}.{Math.Max(parsed.Build, 0)}.{Math.Max(parsed.Revision, 0)}{label}"
            : plain;
    }

    // Builds a project that refers to the packages, and gives the assembly it makes.
    private static string Build(SortedDictionary<string, string> references, string folder)
    {
        var framework = $"net{System.Environment.Version.Major}.{System.Environment.Version.Minor}";
        var key = string.Join('\n', references.Select(r => $"{r.Key}={r.Value}")
            .Prepend(Configuration(folder)).Prepend(folder).Prepend(framework));
        var chosenOrDefault = System.Environment.GetEnvironmentVariable("LISPISH_PACKAGE_CACHE") is { Length: > 0 } chosen
            ? chosen
            : Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData,
                System.Environment.SpecialFolderOption.Create), "lispish", "packages");
        // dotnet is run from inside it, so a relative path would be followed twice.
        var cache = Path.GetFullPath(chosenOrDefault);
        var directory = Path.Combine(cache, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24]);
        var assembly = Path.Combine(directory, "out", "Packages.dll");
        var built = Path.Combine(directory, "built");

        Directory.CreateDirectory(directory);
        // Other processes share the cache, and only one at a time may build here.
        using var held = Hold(Path.Combine(directory, "lock"));

        // A floating version, such as 1.*, can stand for something newer each time, so it is restored again.
        var floating = references.Values.Any(v => v.Contains('*'));
        if (File.Exists(built) && !floating) return assembly;

        var project = Path.Combine(directory, "Packages.csproj");
        new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            new XElement("PropertyGroup",
                new XElement("TargetFramework", framework),
                new XElement("EnableDynamicLoading", true),
                new XElement("RestoreRootConfigDirectory", folder)),
            new XElement("ItemGroup", references.Select(r => new XElement("PackageReference",
                new XAttribute("Include", r.Key), new XAttribute("Version", r.Value))))).Save(project);
        // Empty files, so that those in the folders above don't apply to this project.
        foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
            File.WriteAllText(Path.Combine(directory, name), "<Project />");

        File.Delete(built);
        // NuGet would otherwise keep what it chose last time, as the project has not changed.
        if (floating) Dotnet(["restore", project, "--force", "--no-http-cache", "-nologo"], directory);
        // A newer version's file can have the size and time of the one already there, and must still be copied. It is
        // only when what was restored has changed, as files that another process has loaded cannot be written over.
        var restored = Path.Combine(directory, "obj", "project.assets.json");
        var copied = Path.Combine(directory, "copied");
        var changed = floating && !(File.Exists(copied) && File.ReadAllText(copied) == File.ReadAllText(restored));
        string[] build = ["build", project, "-o", Path.Combine(directory, "out"), "-nologo"];
        Dotnet(changed ? [.. build, "-p:SkipCopyUnchangedFiles=false"] : build, directory);
        if (floating) File.Copy(restored, copied, overwrite: true);
        File.WriteAllText(built, "");
        return assembly;
    }

    // What the nuget.config files that apply say, as NuGet looks for them: in the folder and each one above it, then the
    // user's. A change to any of them, such as to a source, is a different build.
    private static string Configuration(string folder)
    {
        var files = new List<string>();
        for (var directory = new DirectoryInfo(folder); directory is not null; directory = directory.Parent)
            files.AddRange(directory.EnumerateFiles().Where(f => f.Name.Equals("nuget.config", StringComparison.OrdinalIgnoreCase))
                .Select(f => f.FullName));
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        var user = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData);
        foreach (var directory in new[] { Path.Combine(home, ".nuget", "NuGet"), Path.Combine(user, "NuGet") })
            if (Directory.Exists(directory))
                files.AddRange(Directory.EnumerateFiles(directory)
                    .Where(f => Path.GetFileName(f).Equals("nuget.config", StringComparison.OrdinalIgnoreCase)));

        return string.Join('\n', files.Distinct().Select(file =>
        {
            try
            {
                return $"{file}:{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}";
            }
            catch (IOException)
            {
                return file;
            }
        }));
    }

    private static FileStream Hold(string path)
    {
        var waiting = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (File.Exists(path) && waiting.Elapsed < TimeSpan.FromMinutes(5))
            {
                Thread.Sleep(100);
            }
        }
    }

    // How long a restore or build may take: ten minutes, or LISPISH_PACKAGE_TIMEOUT seconds.
    private static TimeSpan Timeout() =>
        int.TryParse(System.Environment.GetEnvironmentVariable("LISPISH_PACKAGE_TIMEOUT"), out var seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : TimeSpan.FromMinutes(10);

    private static void Dotnet(string[] arguments, string directory)
    {
        var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        var start = new ProcessStartInfo(host, arguments)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true // what is typed is for the program
        };

        Process process;
        try
        {
            process = Process.Start(start)!;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new PackageException($"the .NET SDK is needed, and {host} could not be run: {e.Message}")
            {
                Hint = "Install the .NET SDK, or make sure that dotnet is on the PATH."
            };
        }

        using (process)
        {
            process.StandardInput.Close();
            var errors = process.StandardError.ReadToEndAsync();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(Timeout()))
            {
                // dotnet starts others, such as the build server, which hold the pipes open.
                process.Kill(entireProcessTree: true);
                throw new PackageException(
                    $"dotnet {arguments[0]} timed out after {Timeout().TotalSeconds:0} seconds; "
                    + "LISPISH_PACKAGE_TIMEOUT sets how many seconds it may take")
                {
                    Hint = "Check that the package sources can be reached, or allow it longer."
                };
            }

            process.WaitForExit(); // for the output to be complete
            var output = outputTask.Result;
            if (process.ExitCode == 0) return;

            var reasons = (output + errors.Result).Split('\n')
                .Where(line => line.Contains(": error ", StringComparison.Ordinal))
                .Select(line => line[(line.IndexOf(": error ", StringComparison.Ordinal) + 2)..].Split(" [")[0].Trim())
                // What NuGet leaves MSBuild to say of a reference that it could not read.
                .Select(reason => reason.StartsWith("error MSB4181", StringComparison.Ordinal)
                    ? "NuGet could not read an id or a version, and did not say which"
                    : reason)
                .Distinct()
                .ToArray();
            throw new PackageException(
                reasons.Length > 0 ? string.Join("; ", reasons) : (output + errors.Result).Trim())
            {
                Hint = CheckHint
            };
        }
    }

    // Loads every assembly in the output folder, taking the one for this machine where there are several.
    private static void Load(string main)
    {
        var resolver = new AssemblyDependencyResolver(main);
        var found = Directory.EnumerateFiles(Path.GetDirectoryName(main)!, "*.dll", SearchOption.AllDirectories)
            .Where(file => file != main)
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => resolver.ResolveAssemblyToPath(new AssemblyName(name)))
            .OfType<string>()
            .Select(path => (Path: path, Name: AssemblyName.GetAssemblyName(path)))
            .ToArray();

        // Checked before any is loaded, so that a conflict changes nothing. The package's version is compared, as the
        // assembly's is often the same from one release to the next.
        var packages = PackagesIn(Path.ChangeExtension(main, ".deps.json"));
        foreach (var (id, version) in packages)
        {
            if (Loaded.TryGetValue(id, out var existing) && existing != version)
                throw new PackageException(
                    $"{id} {existing} is already loaded, and {version} is needed; "
                    + $"ask for {id} {version} first")
                {
                    Hint = $"Ask for {id} {version} before anything that brings in {existing}."
                };
        }

        var current = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Loading an assembly can ask for the others, so the resolver is there from the start.
        Resolvers.Add(resolver);
        try
        {
            foreach (var (path, name) in found)
            {
                if (current.Contains(name.Name!)) continue;
                try
                {
                    AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
                }
                catch (Exception e) when (e is IOException or BadImageFormatException)
                {
                    throw new PackageException($"{name.Name} cannot be loaded: {e.Message}", e);
                }
            }
        }
        catch
        {
            // Assemblies cannot be unloaded, but a package that did not load should not be searched for others.
            Resolvers.Remove(resolver);
            throw;
        }

        foreach (var (id, version) in packages) Loaded[id] = version;
    }

    // The packages that have an assembly or a native library to load, with the versions that were chosen.
    private static (string Id, string Version)[] PackagesIn(string deps)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(deps));
        return document.RootElement.GetProperty("targets").EnumerateObject()
            .SelectMany(target => target.Value.EnumerateObject())
            .Where(library => new[] { "runtime", "runtimeTargets", "native" }
                .Any(kind => library.Value.TryGetProperty(kind, out _)))
            .Select(library => library.Name.Split('/'))
            .Where(name => name[0] != "Packages") // the project that was built
            .Select(name => (name[0], name[1]))
            .ToArray();
    }
}

/// <summary>A package that could not be loaded: why, and what to do about it where there is something to say.</summary>
internal sealed class PackageException : EvalException
{
    public PackageException(string reason, Exception? cause = null) : base($"package: {reason}", default, cause)
    {
        Reason = reason;
        // As the package form shows it, placed at the call.
        Explain = _ => new Diagnostic("Package could not be loaded")
        {
            Primary = new Label(default, reason), Hint = Hint
        };
    }

    public string Reason { get; }
    public string? Hint { get; init; }
}
