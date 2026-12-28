using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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

    // Lispish has its own copy of this assembly, so a package's is never loaded.
    private const string Abstractions = "lispish.abstractions";

    public static bool IsAbstractions(string id) => id.Equals(Abstractions, StringComparison.OrdinalIgnoreCase);

    private static readonly Lock Loading = new();
    // What has been asked for, as it was written, such as 1.*.
    private static readonly Dictionary<string, string> References = new(StringComparer.OrdinalIgnoreCase);
    // The version of every package that has put something into the process, asked for or depended on. Whatever is
    // restored later keeps to it.
    private static readonly Dictionary<string, string> Loaded = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<AssemblyDependencyResolver> Resolvers = [];
    // What each package that has been restored gives Lispish, and what it depends on.
    private static readonly Dictionary<string, PackageLibrary> Given = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The dotnet that a test has run in place of the real one.</summary>
    public static readonly AsyncLocal<string?> TestHost = new();

    /// <summary>
    /// The cache for a test that restores in its own process, as LISPISH_PACKAGE_CACHE is shared by every test that is
    /// running.
    /// </summary>
    public static readonly AsyncLocal<string?> TestCache = new();

    /// <summary>What a test has make a library's package in place of dotnet pack, given the .csproj and the folder.</summary>
    public static readonly AsyncLocal<Action<string, string>?> TestPack = new();

    /// <summary>The assembly whose dependencies are the packages.</summary>
    public const string MainAssembly = "Packages.dll";

    /// <summary>What packages are restored for: the .NET that is running.</summary>
    public static string Framework => $"net{System.Environment.Version.Major}.{System.Environment.Version.Minor}";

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
    /// <param name="lockFile">A lock file whose versions are kept to. It is not written to.</param>
    public static void Add(IReadOnlyList<(string Id, string Version)> packages, string folder, string? lockFile = null)
    {
        lock (Loading)
        {
            var added = packages.Where(p => !IsLoaded(p.Id, p.Version)).ToArray();
            if (added.Length == 0) return;
            Reporting(() => Load(BuildAgainstLoaded(added, folder, lockFile)));
            foreach (var (id, version) in added) References[id] = version;
        }
    }

    /// <summary>Loads a library that was packed here, along with what its package depends on.</summary>
    /// <param name="folder">Where nuget.config is looked for, from here upwards.</param>
    public static void AddPacked(PackageLibrary library, IReadOnlyList<string> assemblies,
        IReadOnlyList<(string Id, string Version)> dependencies, string folder)
    {
        lock (Loading)
        {
            if (dependencies.Count > 0) Add(dependencies, folder);
            Reporting(() => LoadNew(assemblies));
            Given[library.Id] = library;
        }
    }

    /// <summary>Runs dotnet pack on a project, into a folder.</summary>
    /// <exception cref="PackageException">It could not: with what dotnet said was wrong, a line for each.</exception>
    public static void PackProject(string csproj, string into)
    {
        if (TestPack.Value is { } made)
        {
            made(csproj, into);
            return;
        }

        var folder = Path.GetDirectoryName(csproj)!;
        Dotnet(["pack", csproj, "-c", "Release", "-o", into, "-nologo"], folder, refused: said =>
        {
            // With where each is, from the library's folder.
            var wrong = ErrorLines(said).Select(line => Folders.FromFolder(line, folder)).ToArray();
            return new PackageException($"{Path.GetFileName(csproj)} does not build:\n"
                                        + (wrong.Length > 0 ? string.Join('\n', wrong) : said.Trim()));
        });
    }

    /// <summary>Loads what <see cref="Restore"/> put in a project's folder.</summary>
    public static void AddRestored(string main, IReadOnlyList<(string Id, string Version)> listed)
    {
        lock (Loading)
        {
            var added = listed.Where(p => !IsLoaded(p.Id, p.Version)).ToArray();
            if (added.Length == 0) return;
            Reporting(() => Load(main));
            foreach (var (id, version) in added) References[id] = version;
        }
    }

    // Whether what is loaded will do: it was asked for so, or the version that was chosen is one that this allows.
    private static bool IsLoaded(string id, string version)
    {
        var asked = References.GetValueOrDefault(id);
        var chosen = Loaded.GetValueOrDefault(id);
        if (asked is not null && PackageVersions.Normalised(asked) == PackageVersions.Normalised(version)) return true;
        if (chosen is not null && PackageVersions.Allows(version, chosen)) return true;
        var existing = asked ?? chosen;
        if (existing is null) return false;
        throw new PackageException($"{id} {existing} is already loaded, so {version} cannot be")
        {
            Hint = asked is null
                ? $"Ask for {id} {version} before anything that brings in {existing}."
                : $"A program can load one version of a package. Ask for {id} {existing} instead."
        };
    }

    /// <summary>
    /// For a test that loads packages in its own process, so that what is restored later there does not ask for them.
    /// </summary>
    public static void Forget(string prefix)
    {
        lock (Loading)
        {
            foreach (var known in new[] { References, Loaded })
            foreach (var id in known.Keys.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
                known.Remove(id);
            foreach (var id in Given.Keys.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
                Given.Remove(id);
        }
    }

    /// <summary>
    /// What these packages give Lispish, and those they depend on, each after all that it depends on. The packages have
    /// to have been added.
    /// </summary>
    public static IReadOnlyList<PackageLibrary> Closure(IEnumerable<string> ids)
    {
        lock (Loading) return Closure(ids, Given.GetValueOrDefault);
    }

    /// <summary>As <see cref="Closure(IEnumerable{string})"/>, of the packages that <paramref name="find"/> knows.</summary>
    public static IReadOnlyList<PackageLibrary> Closure(IEnumerable<string> ids, Func<string, PackageLibrary?> find)
    {
        var found = new List<PackageLibrary>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids) Visit(id);
        return found;

        void Visit(string id)
        {
            if (!seen.Add(id) || find(id) is not { } library) return;
            foreach (var need in library.DependsOn) Visit(need);
            found.Add(library);
        }
    }

    /// <summary>
    /// What the packages that were restored into a folder give Lispish, by id. Nothing of them is loaded.
    /// </summary>
    /// <param name="main">The <see cref="MainAssembly"/> of the folder.</param>
    public static IReadOnlyDictionary<string, PackageLibrary> ReadRestored(string main) =>
        LibrariesIn(main, PackagesIn(Path.ChangeExtension(main, ".deps.json")), _ => null)
            .ToDictionary(l => l.Id, StringComparer.OrdinalIgnoreCase);

    // Those that have been read already are not read again.
    private static IEnumerable<PackageLibrary> LibrariesIn(
        string main, Resolved[] resolved, Func<string, PackageLibrary?> read) =>
        resolved
            .Where(p => !IsAbstractions(p.Id))
            .Select(p => read(p.Id) is { } had && had.Version == p.Version
                ? had
                : PackageLibrary.Read(p.Id, p.Version, p.DependsOn,
                    p.Assemblies.Select(file => Path.Combine(Path.GetDirectoryName(main)!, file))));

    // Builds what is added along with what is loaded, at the versions that are loaded, so that those are chosen again.
    private static string BuildAgainstLoaded(
        IReadOnlyList<(string Id, string Version)> added, string folder, string? lockFile)
    {
        var direct = new SortedDictionary<string, string>(References, StringComparer.OrdinalIgnoreCase);
        foreach (var id in References.Keys)
            if (Loaded.TryGetValue(id, out var version)) direct[id] = version;
        foreach (var (id, version) in added) direct[id] = version;
        var all = new SortedDictionary<string, string>(Loaded, StringComparer.OrdinalIgnoreCase);
        foreach (var (id, version) in direct) all[id] = version;
        try
        {
            return Build(all, folder, lockFile);
        }
        // NU1605 is NuGet refusing to go back to a version that a dependency has passed. Without the pins on
        // dependencies it chooses the newer one, and loading it says which is in the way.
        catch (PackageException e) when (all.Count > direct.Count && e.Reason.Contains("NU1605", StringComparison.Ordinal))
        {
            return Build(direct, folder, lockFile);
        }
    }

    private static void Reporting(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or BadImageFormatException or JsonException)
        {
            throw new PackageException(e.Message, e);
        }
    }

    /// <summary>
    /// Restores packages against a lock file, which NuGet writes, builds them for every platform and gives the folder
    /// that they are in to <paramref name="take"/>.
    /// </summary>
    /// <param name="locked">Whether to fail where the lock file would have to change.</param>
    public static void Publish(
        IReadOnlyList<(string Id, string Version)> packages, string folder, string lockFile, bool locked,
        Action<string> take) => Reporting(() =>
    {
        var references = new SortedDictionary<string, string>(
            packages.ToDictionary(p => p.Id, p => p.Version), StringComparer.OrdinalIgnoreCase);
        var directory = Directory.CreateDirectory(Path.Combine(Cache(), Key("restore", folder, Configuration(folder))))
            .FullName;
        using var held = Hold(Path.Combine(directory, "lock"));
        var project = WriteProject(directory, references, folder, lockFile);

        var output = Path.Combine(directory, "out");
        if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
        // --force, so that a lock file that has been deleted is written again. What it pins is still kept to.
        string[] restore = ["restore", project, "--force", "-nologo"];
        if (references.Values.Any(v => v.Contains('*'))) restore = [.. restore, "--no-http-cache"];
        if (locked) restore = [.. restore, "--locked-mode"];
        Dotnet(restore, directory, references.Values);
        Dotnet(["build", project, "--no-restore", "-o", output, "-nologo"], directory, references.Values);
        take(output);
    });

    public static string Cache()
    {
        var chosenOrDefault = TestCache.Value
            ?? (System.Environment.GetEnvironmentVariable("LISPISH_PACKAGE_CACHE") is { Length: > 0 } chosen
            ? chosen
            : Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData,
                System.Environment.SpecialFolderOption.Create), "lispish", "packages"));
        // dotnet is run from inside it, so a relative path would be followed twice.
        return Path.GetFullPath(chosenOrDefault);
    }

    private static string Key(params IEnumerable<string> parts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', parts.Prepend(Framework)))))[..24];

    // A project that refers to the packages.
    private static string WriteProject(
        string directory, SortedDictionary<string, string> references, string folder, string? lockFile)
    {
        var project = Path.Combine(directory, "Packages.csproj");
        new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            new XElement("PropertyGroup",
                new XElement("TargetFramework", Framework),
                new XElement("EnableDynamicLoading", true),
                new XElement("RestoreRootConfigDirectory", folder),
                lockFile is null ? null : new[]
                {
                    new XElement("RestorePackagesWithLockFile", true), new XElement("NuGetLockFilePath", lockFile)
                }),
            new XElement("ItemGroup", references.Select(r => new XElement("PackageReference",
                new XAttribute("Include", r.Key), new XAttribute("Version", r.Value))))).Save(project);
        // Empty files, so that those in the folders above don't apply to this project.
        foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
            File.WriteAllText(Path.Combine(directory, name), "<Project />");
        return project;
    }

    // Builds a project that refers to the packages, and gives the assembly it makes.
    private static string Build(SortedDictionary<string, string> references, string folder, string? lockFile)
    {
        var pinned = lockFile is null ? null : File.ReadAllText(lockFile);
        var key = Key(references.Select(r => $"{r.Key}={r.Value}")
            .Prepend(pinned ?? "").Prepend(Configuration(folder)).Prepend(folder));
        var directory = Path.Combine(Cache(), key);
        var assembly = Path.Combine(directory, "out", MainAssembly);
        var built = Path.Combine(directory, "built");

        Directory.CreateDirectory(directory);
        // Other processes share the cache, and only one at a time may build here.
        using var held = Hold(Path.Combine(directory, "lock"));

        // A floating version, such as 1.*, can stand for something newer each time, so it is restored again. A lock file
        // says which it stands for, where it was made for all that is asked for.
        var floating = references.Values.Any(v => v.Contains('*')) && !(pinned is not null && Covers(pinned, references));
        if (File.Exists(built) && !floating) return assembly;

        // A copy, as NuGet writes to it where it no longer matches, and only lispish restore writes to the project's.
        var copy = pinned is null ? null : Path.Combine(directory, "packages.lock.json");
        if (copy is not null) File.WriteAllText(copy, pinned);
        var project = WriteProject(directory, references, folder, copy);

        File.Delete(built);
        // NuGet would otherwise keep what it chose last time, as the project has not changed.
        if (floating) Dotnet(["restore", project, "--force", "--no-http-cache", "-nologo"], directory, references.Values);
        // A newer version's file can have the size and time of the one already there, and must still be copied. It is
        // only when what was restored has changed, as files that another process has loaded cannot be written over.
        var restored = Path.Combine(directory, "obj", "project.assets.json");
        var copied = Path.Combine(directory, "copied");
        var changed = floating && !(File.Exists(copied) && File.ReadAllText(copied) == File.ReadAllText(restored));
        string[] build = ["build", project, "-o", Path.Combine(directory, "out"), "-nologo"];
        Dotnet(changed ? [.. build, "-p:SkipCopyUnchangedFiles=false"] : build, directory, references.Values);
        if (floating) File.Copy(restored, copied, overwrite: true);
        File.WriteAllText(built, "");
        return assembly;
    }

    // Whether a lock file was made for these references, so that NuGet keeps to it.
    private static bool Covers(string lockFile, SortedDictionary<string, string> references)
    {
        using var document = JsonDocument.Parse(lockFile);
        if (!document.RootElement.GetProperty("dependencies").TryGetProperty(Framework, out var locked)) return false;
        var direct = locked.EnumerateObject()
            .Where(p => p.Value.GetProperty("type").GetString() == "Direct")
            .ToDictionary(p => p.Name, p => p.Value.GetProperty("requested").GetString(), StringComparer.OrdinalIgnoreCase);
        return references.All(r => direct.TryGetValue(r.Key, out var requested)
            && (!r.Value.Contains('*') || requested == $"[{r.Value}, )"));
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

    // Runs dotnet, and where it fails says what refused does of what it printed.
    private static void Dotnet(string[] arguments, string directory, IReadOnlyCollection<string>? versions = null,
        Func<string, PackageException>? refused = null)
    {
        var host = TestHost.Value
            ?? (System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet");
        var result = Run(host, arguments, directory);
        if (result is { Status: 0 }) return;
        // Asked only now: where only a runtime is installed, dotnet says of a build whatever it likes, and at length.
        if (result is null || !HasSdk(host, directory)) throw NoSdk();

        var said = result.Value.Output + result.Value.Errors;
        throw (refused ?? Refused)(said);

        PackageException Refused(string said)
        {
            var reasons = Reasons(said, versions);
            return new PackageException(reasons.Length > 0 ? string.Join("; ", reasons) : said.Trim()) { Hint = CheckHint };
        }
    }

    // The errors among what dotnet printed, without the project that each was for.
    internal static string[] Reasons(string said, IReadOnlyCollection<string>? versions = null) => ErrorLines(said)
        .Select(line => line[(line.IndexOf(": error ", StringComparison.Ordinal) + 2)..])
        // An error with no code, as the .NET 10 SDK has for a version that it cannot read.
        .Select(reason => reason.StartsWith("error : ", StringComparison.Ordinal) ? reason["error : ".Length..] : reason)
        // What NuGet leaves MSBuild to say of a reference that it could not read, as with the .NET 11 SDK.
        .SelectMany(reason => reason.StartsWith("error MSB4181", StringComparison.Ordinal)
            ? Unreadable(versions ?? [])
            : [reason])
        .Distinct()
        .ToArray();

    // In the words that the .NET 10 SDK has for it.
    private static string[] Unreadable(IReadOnlyCollection<string> versions)
    {
        var named = versions
            .Where(version => !version.Trim('[', ']', '(', ')').Split(',').All(IsVersionOrEmpty))
            .Select(version => $"'{version}' is not a valid version string.")
            .ToArray();
        return named.Length > 0 ? named : ["NuGet could not read an id or a version, and did not say which"];
    }

    // Loose enough that a version NuGet can read is never named as one it cannot.
    private static bool IsVersionOrEmpty(string bound) => bound.Trim() is var version
        && (version.Length == 0
            || Regex.IsMatch(version, @"^[0-9*]+(\.[0-9*]+){0,3}(-[0-9A-Za-z.*-]+)?(\+[0-9A-Za-z.-]+)?$"));

    // The lines that are errors, without the project that each was for.
    private static IEnumerable<string> ErrorLines(string said) => said.Split('\n')
        .Where(line => line.Contains(": error ", StringComparison.Ordinal))
        .Select(line => WithoutProject(line.Trim()))
        .Distinct();

    // MSBuild ends a line with the project it was building, in brackets. A version range has brackets too.
    private static string WithoutProject(string reason) =>
        reason.EndsWith(']') && reason.LastIndexOf(" [", StringComparison.Ordinal) is var at and >= 0
            ? reason[..at].Trim()
            : reason;

    private static bool HasSdk(string host, string directory) =>
        Run(host, ["--list-sdks"], directory) is { } listed
        && (listed.Status != 0 || !string.IsNullOrWhiteSpace(listed.Output));

    // Runs dotnet and waits for it. Null if it could not be started.
    private static (int Status, string Output, string Errors)? Run(string host, string[] arguments, string directory)
    {
        var start = new ProcessStartInfo(host, arguments)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true // what is typed is for the program
        };

        Process started;
        try
        {
            started = Process.Start(start)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }

        using var process = started;
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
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
        return (process.ExitCode, output.Result, errors.Result);
    }

    private static PackageException NoSdk() =>
        new("restoring packages needs the .NET SDK, and there is none here")
        {
            NeedsSdk = true,
            Hint = "List the package in :packages of a project.lsp, run lispish restore where the .NET SDK is, and run "
                + "the project here. Or install the .NET SDK here, with dotnet on the PATH."
        };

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
        var resolved = PackagesIn(Path.ChangeExtension(main, ".deps.json"));
        RefuseLaterAbstractions(resolved);
        var loading = resolved
            .Where(p => p.HasAssets && !IsAbstractions(p.Id))
            .ToArray();
        foreach (var (id, version, _, _, _) in loading)
        {
            if (Loaded.TryGetValue(id, out var existing) && existing != version)
                throw new PackageException(
                    $"{id} {existing} is already loaded, and {version} is needed; "
                    + $"ask for {id} {version} first")
                {
                    Hint = $"Ask for {id} {version} before anything that brings in {existing}."
                };
        }

        // Read before anything is loaded too, so that a package that may not be used changes nothing.
        var libraries = LibrariesIn(main, resolved, Given.GetValueOrDefault).ToArray();

        // Loading an assembly can ask for the others, so the resolver is there from the start.
        Resolvers.Add(resolver);
        try
        {
            LoadNew(found.Select(f => f.Path));
        }
        catch
        {
            // Assemblies cannot be unloaded, but a package that did not load should not be searched for others.
            Resolvers.Remove(resolver);
            throw;
        }

        foreach (var (id, version, _, _, _) in loading) Loaded[id] = version;
        foreach (var library in libraries) Given[library.Id] = library;
    }

    // Loads those that the process has none of by name.
    private static void LoadNew(IEnumerable<string> assemblies)
    {
        var current = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in assemblies)
        {
            try
            {
                if (!current.Contains(AssemblyName.GetAssemblyName(path).Name!))
                    AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
            }
            catch (Exception e) when (e is IOException or BadImageFormatException)
            {
                throw new PackageException($"{Path.GetFileNameWithoutExtension(path)} cannot be loaded: {e.Message}", e);
            }
        }
    }

    // A package built against a later release would otherwise fail where it first used what that release added.
    private static void RefuseLaterAbstractions(Resolved[] resolved)
    {
        var needed = resolved
            .FirstOrDefault(p => p.Id.Equals(Abstractions, StringComparison.OrdinalIgnoreCase))?.Version;
        var by = resolved.FirstOrDefault(p => p.DependsOn.Contains(Abstractions, StringComparer.OrdinalIgnoreCase));
        RefuseLaterAbstractions(needed, by is null ? "the program" : $"{by.Id} {by.Version}", by?.Id);
    }

    /// <summary>Refuses a package that needs a later lispish.abstractions than the one of this release.</summary>
    /// <param name="needed">The version it asks for, or a range that starts at it, or null if it asks for none.</param>
    /// <param name="who">What needs it.</param>
    /// <param name="id">The package's id, if there is one to ask for an older version of.</param>
    public static void RefuseLaterAbstractions(string? needed, string who, string? id)
    {
        needed = needed?.TrimStart('[', '(').Split(',')[0].TrimEnd(']');
        if (needed is not { Length: > 0 } || PackageVersions.Compare(needed, LispishVersion.Current) <= 0) return;
        throw new PackageException(
            $"{who} needs {Abstractions} {needed}, and this is Lispish {LispishVersion.Current}")
        {
            Hint = $"Run it with Lispish {needed} or later, or ask for an older version of {id ?? Abstractions}."
        };
    }

    /// <summary>A package that a restore chose.</summary>
    /// <param name="HasAssets">Whether it has an assembly or a native library to load.</param>
    /// <param name="Assemblies">The file names of its assemblies.</param>
    private sealed record Resolved(string Id, string Version, bool HasAssets, string[] DependsOn, string[] Assemblies);

    // Every package that was chosen.
    private static Resolved[] PackagesIn(string deps)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(deps));
        return document.RootElement.GetProperty("targets").EnumerateObject()
            .SelectMany(target => target.Value.EnumerateObject())
            .Select(library => (
                Name: library.Name.Split('/'),
                HasAssets: new[] { "runtime", "runtimeTargets", "native" }
                    .Any(kind => library.Value.TryGetProperty(kind, out _)),
                DependsOn: library.Value.TryGetProperty("dependencies", out var needs)
                    ? needs.EnumerateObject().Select(need => need.Name).ToArray()
                    : [],
                // The build puts each beside the main assembly.
                Assemblies: library.Value.TryGetProperty("runtime", out var runtime)
                    ? runtime.EnumerateObject().Select(file => Path.GetFileName(file.Name)).ToArray()
                    : []))
            .Where(library => library.Name[0] != "Packages") // the project that was built
            .Select(library => new Resolved(
                library.Name[0], library.Name[1], library.HasAssets, library.DependsOn, library.Assemblies))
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

    /// <summary>Whether it is that there is no SDK to restore with.</summary>
    public bool NeedsSdk { get; init; }
}
