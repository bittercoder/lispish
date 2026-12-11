using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Lispish;

/// <summary>
/// Loads NuGet packages. As in a .csproj, the references are restored together, by the .NET SDK, so versions and
/// dependencies are chosen and nuget.config is read just as for a C# project: a project listing them is built, and what
/// it puts in its output folder is loaded. Assemblies cannot be unloaded, so this is shared by the whole process.
/// </summary>
internal static class Packages
{
    private static readonly Lock Loading = new();
    private static readonly Dictionary<string, string> References = new(StringComparer.OrdinalIgnoreCase);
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
    public static void Add(string id, string version, string folder)
    {
        lock (Loading)
        {
            if (References.TryGetValue(id, out var existing))
            {
                if (existing == version) return;
                throw new EvalException(
                    $"package: {id} {existing} is already loaded, so {version} cannot be", default);
            }

            var wanted = new SortedDictionary<string, string>(References, StringComparer.OrdinalIgnoreCase)
            {
                [id] = version
            };
            Load(Build(wanted, folder));
            References[id] = version;
        }
    }

    // Builds a project that refers to the packages, and gives the assembly it makes.
    private static string Build(SortedDictionary<string, string> references, string folder)
    {
        var framework = $"net{System.Environment.Version.Major}.{System.Environment.Version.Minor}";
        var key = string.Join('\n', references.Select(r => $"{r.Key}={r.Value}").Prepend(folder).Prepend(framework));
        var cache = System.Environment.GetEnvironmentVariable("LISPISH_PACKAGE_CACHE") is { Length: > 0 } chosen
            ? chosen
            : Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData,
                System.Environment.SpecialFolderOption.Create), "lispish", "packages");
        var directory = Path.Combine(cache, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24]);
        var assembly = Path.Combine(directory, "out", "Packages.dll");
        var built = Path.Combine(directory, "built");

        // A floating version, such as 1.*, can stand for something newer each time, so it is restored again.
        if (File.Exists(built) && !references.Values.Any(v => v.Contains('*'))) return assembly;

        Directory.CreateDirectory(directory);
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
        Dotnet(["build", project, "-o", Path.Combine(directory, "out"), "-nologo"], directory);
        File.WriteAllText(built, "");
        return assembly;
    }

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
            throw new EvalException($"package: the .NET SDK is needed, and {host} could not be run: {e.Message}", default);
        }

        using (process)
        {
            process.StandardInput.Close();
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode == 0) return;

            var reasons = (output + errors.Result).Split('\n')
                .Where(line => line.Contains(": error ", StringComparison.Ordinal))
                .Select(line => line[(line.IndexOf(": error ", StringComparison.Ordinal) + 2)..].Split(" [")[0].Trim())
                .Distinct()
                .ToArray();
            throw new EvalException(
                $"package: {(reasons.Length > 0 ? string.Join("; ", reasons) : output.Trim())}", default);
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

        // Checked before any is loaded, so that a failure changes nothing.
        var current = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName())
            .ToLookup(n => n.Name!, n => n.Version, StringComparer.OrdinalIgnoreCase);
        foreach (var (_, name) in found)
        {
            if (Loaded.ContainsKey(name.Name!) && current[name.Name!].All(v => v < name.Version))
                throw new EvalException(
                    $"package: {name.Name} {name.Version} is needed, but an older one is already loaded; "
                    + "ask for this package first", default);
        }

        Resolvers.Add(resolver);
        foreach (var (path, name) in found)
        {
            if (current.Contains(name.Name!)) continue;
            try
            {
                AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
                Loaded[name.Name!] = path;
            }
            catch (Exception e) when (e is IOException or BadImageFormatException)
            {
                throw new EvalException($"package: {name.Name} cannot be loaded: {e.Message}", default, e);
            }
        }
    }
}
