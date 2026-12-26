using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Lispish;

/// <summary>
/// The folder of a library: a .csproj whose package holds .lsp files, a C# extension or both. What <c>lispish test</c>,
/// <c>check</c> and <c>pack</c> see of it is the package that <c>dotnet pack</c> makes, judged as loading would judge it.
/// </summary>
internal sealed partial class Library
{
    private const string Abstractions = "lispish.abstractions";

    private Library(string csproj) => Csproj = csproj;

    public string Csproj { get; }
    public string Folder => Path.GetDirectoryName(Csproj)!;

    /// <summary>The library that a folder holds, or null if none of its .csproj files is one of a library.</summary>
    public static Library? Find(string folder, string command)
    {
        if (!Directory.Exists(folder)) return null;
        var found = Projects(folder).Where(IsMarked).ToArray();
        return found switch
        {
            [] => null,
            [var one] => new Library(Path.GetFullPath(one)),
            _ => throw Several(folder, found, command)
        };
    }

    /// <summary>The one .csproj of a folder, whatever it says, or null if there is none or more than one.</summary>
    public static Library? Only(string folder) =>
        Directory.Exists(folder) && Projects(folder) is [var one] ? new Library(Path.GetFullPath(one)) : null;

    /// <summary>The library in a folder or the nearest one above it, unless a project is nearer.</summary>
    public static Library? Above(string folder, string command)
    {
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
        {
            if (Project.Find(at) is not null) return null;
            if (Find(at, command) is { } found) return found;
        }

        return null;
    }

    /// <summary>
    /// Whether it refers to anything, such as another library or what C# extends Lispish with, so that its sources can use
    /// names that only building it tells.
    /// </summary>
    public bool HasReferences =>
        XDocument.Load(Csproj).Descendants().Any(x => x.Name.LocalName == "PackageReference");

    private static string[] Projects(string folder) =>
        [.. Directory.GetFiles(folder, "*.csproj").Order(StringComparer.Ordinal)];

    private static EvalException Several(string folder, IEnumerable<string> found, string command) =>
        EvalException.CommandLine(
            $"{command}: there is more than one library in one folder: "
            + string.Join(", ", found.Select(Path.GetFileName)),
            "More than one library", "Keep each library in a folder of its own.");

    // Whether a .csproj says anything that only a library for Lispish says.
    private static bool IsMarked(string csproj)
    {
        XDocument project;
        try
        {
            project = XDocument.Load(csproj);
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            return false;
        }

        // A program that hosts Lispish may say the same things, and is not packed.
        bool Sets(string property, string value) => project.Descendants().Any(x =>
            x.Name.LocalName == property && x.Value.Trim().EndsWith(value, StringComparison.OrdinalIgnoreCase));
        if (Sets("OutputType", "Exe") || Sets("IsPackable", "false")) return false;
        return project.Descendants().Any(x => x.Name.LocalName switch
        {
            "EmbeddedResource" => ((string?)x.Attribute("LogicalName")
                                   ?? x.Elements().FirstOrDefault(n => n.Name.LocalName == "LogicalName")?.Value)
                ?.StartsWith(PackageLibrary.ResourceFolder, StringComparison.Ordinal) == true,
            "PackageReference" => Abstractions.Equals((string?)x.Attribute("Include"), StringComparison.OrdinalIgnoreCase),
            "AssemblyMetadata" => (string?)x.Attribute("Include") == "Lispish",
            _ => false
        });
    }

    /// <summary>A library that has been built, and loaded into this process.</summary>
    /// <param name="Ids">Its id, and those of the packages that it depends on.</param>
    /// <param name="FileName">The name of its .nupkg.</param>
    /// <param name="Package">The .nupkg that dotnet pack made.</param>
    public sealed record Opened(PackageLibrary Built, IReadOnlyList<string> Ids, string FileName, byte[] Package)
    {
        public void Give(Evaluator evaluator) => evaluator.ReferencePackages(Ids);
    }

    /// <summary>Packs the library, and loads what is in the package.</summary>
    /// <exception cref="EvalException">It does not build, or what it built could not be used.</exception>
    public Opened Open(string command)
    {
        var temporary = Directory.CreateTempSubdirectory("lispish-pack-").FullName;
        PackageException failed;
        try
        {
            Packages.PackProject(Csproj, temporary);
            var made = Directory.GetFiles(temporary, "*.nupkg").Single();
            var bytes = File.ReadAllBytes(made);
            var (library, assemblies, dependencies) = Read(made);
            Packages.AddPacked(library, assemblies, dependencies, Folder);
            var opened = new Opened(
                library, [library.Id, .. library.DependsOn], Path.GetFileName(made), bytes);
            // Its extensions register, and its names meet those of what it depends on.
            using var evaluator = new Evaluator();
            opened.Give(evaluator);
            return opened;
        }
        catch (PackageException e)
        {
            failed = e;
        }
        finally
        {
            Directory.Delete(temporary, recursive: true);
        }

        // Thrown outside the catch, so that this is where it is seen to be raised from.
        throw EvalException.CommandLine($"{command}: {failed.Reason}", "Library cannot be used",
            failed.NeedsSdk ? "Install the .NET SDK, or make sure that dotnet is on the PATH."
            : failed.Hint ?? $"Put this right in {Path.GetFileName(Csproj)} or its sources, and run lispish {command} again.",
            cause: failed);
    }

    // The library that is in a package, with the assemblies it was read from and what the package depends on.
    private static (PackageLibrary, IReadOnlyList<string>, IReadOnlyList<(string Id, string Version)>) Read(string nupkg)
    {
        using var package = ZipFile.OpenRead(nupkg);
        using var nuspec = package.Entries.Single(e => !e.FullName.Contains('/')
            && e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase)).Open();
        var metadata = XDocument.Load(nuspec).Root!.Elements().Single(x => x.Name.LocalName == "metadata");
        string Said(string name) => metadata.Elements().Single(x => x.Name.LocalName == name).Value;

        var libraries = package.Entries
            .Select(e => (Entry: e, Parts: e.FullName.Split('/')))
            .Where(e => e.Parts is ["lib", _, var file] && file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => e.Parts[1])
            .ToArray();
        var chosen = libraries.Where(g => Rank(g.Key) is not null).MaxBy(g => Rank(g.Key));
        if (chosen is null)
            throw new PackageException($"the package holds no assembly for {Packages.Framework}")
            {
                Hint = "Target net10.0, which runs on every .NET that Lispish does."
            };

        // Named by what is in them, so that a process that has loaded one still has its file.
        var held = chosen.Select(e =>
        {
            using var bytes = new MemoryStream();
            using (var from = e.Entry.Open()) from.CopyTo(bytes);
            return (Name: e.Parts[2], Bytes: bytes.ToArray());
        }).ToArray();
        var folder = Path.Combine(Packages.Cache(), "library",
            Convert.ToHexString(SHA256.HashData([.. held.SelectMany(h => h.Bytes)]))[..24]);
        Directory.CreateDirectory(folder);
        var assemblies = held.Select(h =>
        {
            var to = Path.Combine(folder, h.Name);
            if (File.Exists(to)) return to;
            var partial = Path.Combine(folder, Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(partial, h.Bytes);
            File.Move(partial, to, overwrite: true);
            return to;
        }).ToArray();

        var dependencies = Dependencies(metadata, chosen.Key);
        var library = PackageLibrary.Read(Said("id"), Said("version"), [.. dependencies.Select(d => d.Id)], assemblies);
        return (library, assemblies, dependencies);
    }

    // How well a folder of a package suits the .NET that is running, or null if it does not.
    private static (int, Version)? Rank(string framework) =>
        FrameworkFolder().Match(framework) is { Success: true } match
        && Version.Parse(match.Groups["version"].Value) is var version
            ? match.Groups["standard"].Success ? (0, version)
            : version.Major <= System.Environment.Version.Major ? (1, version) : null
            : null;

    [GeneratedRegex(@"^net(?<standard>standard)?(?<version>\d+\.\d+)$")]
    private static partial Regex FrameworkFolder();

    // What the package depends on, for the folder of it that was chosen. A dependency's version may be a range, which a
    // PackageReference takes as it is.
    private static IReadOnlyList<(string Id, string Version)> Dependencies(XElement metadata, string framework)
    {
        var groups = metadata.Descendants().Where(x => x.Name.LocalName == "group").ToArray();
        var group = groups.FirstOrDefault(g => Same((string?)g.Attribute("targetFramework"), framework));
        return [.. (group?.Elements() ?? [])
            .Where(x => x.Name.LocalName == "dependency")
            .Select(x => ((string)x.Attribute("id")!, (string?)x.Attribute("version") ?? "*"))];

        // A nuspec writes net10.0 and .NETStandard2.0.
        static bool Same(string? written, string folder) =>
            written is not null
            && string.Equals(written.TrimStart('.'), folder, StringComparison.OrdinalIgnoreCase);
    }
}
