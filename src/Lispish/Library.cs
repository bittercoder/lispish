using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Lispish;

/// <summary>
/// The folder of a library: a .csproj whose package holds .lsp files, a C# extension or both. What <c>lispish test</c>,
/// <c>check</c> and <c>pack</c> see of it is the package that <c>dotnet pack</c> makes, judged as loading would judge it.
/// </summary>
internal sealed partial class Library
{
    private Library(string csproj) => Csproj = csproj;

    public string Csproj { get; }
    public string Folder => Path.GetDirectoryName(Csproj)!;

    /// <summary>
    /// The library that a folder holds: a folder with no project.lsp, and a .csproj with the metadata named Lispish,
    /// which is what marks a library. Null if the folder is not one. Every command tells the two apart by this.
    /// </summary>
    /// <param name="passOverSeveral">Whether more than one is taken for none, rather than refused.</param>
    public static Library? Find(string folder, string command, bool passOverSeveral = false)
    {
        if (Project.Find(folder) is not null) return null;
        var found = MarkedIn(folder);
        return found.Count switch
        {
            0 => null,
            1 => new Library(Path.GetFullPath(found[0])),
            _ => passOverSeveral ? null : throw Several(found, command)
        };
    }

    /// <summary>The library in a folder or the nearest one above it, as far up as the repository that it is in.</summary>
    public static Library? Above(string folder, string command, bool passOverSeveral = false)
    {
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
        {
            if (Project.Find(at) is not null) return null;
            if (Find(at, command, passOverSeveral) is { } found) return found;
            if (Path.Exists(Path.Combine(at, ".git"))) return null;
        }

        return null;
    }

    /// <summary>The .csproj files of a folder that are marked as libraries.</summary>
    public static IReadOnlyList<string> MarkedIn(string folder) => [.. ProjectsIn(folder).Where(IsMarked)];

    /// <summary>The .csproj files of a folder. None for one that is not there, or cannot be listed.</summary>
    public static IReadOnlyList<string> ProjectsIn(string folder)
    {
        try
        {
            return [.. Directory.GetFiles(folder, "*.csproj").Order(StringComparer.Ordinal)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private const string LanguageName = "Lispish.Language";

    /// <summary>The setting that a library's .csproj has for every file of it to be loose.</summary>
    public const string LooseMetadata = $"<AssemblyMetadata Include=\"{LanguageName}\" Value=\":types :loose\" />";

    /// <summary>What a .csproj says of the language, as the element that says it; null if it says nothing.</summary>
    public static XElement? LanguageOf(XDocument project) =>
        LibraryCheck.Elements(project, "AssemblyMetadata")
            .LastOrDefault(x => (string?)x.Attribute("Include") == LanguageName);

    /// <summary>The settings of such an element, read as <c>(language ...)</c> in a file is; null if they do not read.</summary>
    public static List? LanguageClauseOf(XElement element)
    {
        try
        {
            return Parser.ParseAll($"(language {(string?)element.Attribute("Value")})") is [List clause] ? clause : null;
        }
        catch (ParseException)
        {
            return null;
        }
    }

    /// <summary>Whether the library asks for strict types in every file; null if its .csproj does not say.</summary>
    public bool? Strict =>
        LibraryCheck.Load(Csproj) is { } project && LanguageOf(project) is { } element
        && LanguageClauseOf(element) is { } clause
            ? LanguageClause.Strict(clause)
            : null;

    private static bool IsMarked(string csproj) =>
        LibraryCheck.Load(csproj) is { } project
        && LibraryCheck.Elements(project, "AssemblyMetadata").Any(x => (string?)x.Attribute("Include") == "Lispish");

    private static EvalException Several(IEnumerable<string> found, string command) =>
        EvalException.CommandLine(
            $"{command}: there is more than one library in one folder: "
            + string.Join(", ", found.Select(Path.GetFileName)),
            "More than one library", "Keep each library in a folder of its own.");

    /// <summary>
    /// Whether it refers to anything, such as another library or what C# extends Lispish with, so that its sources can use
    /// names that only building it tells. A reference that is kept private, as an analyzer's is, adds none.
    /// </summary>
    public bool HasReferences => ReadBy().Any(file => LibraryCheck.Load(file) is { } project
        && (LibraryCheck.Elements(project, "ProjectReference").Any()
            || LibraryCheck.Elements(project, "PackageReference").Any(AddsNames)));

    private static bool AddsNames(XElement reference) =>
        Packages.IsAbstractions((string?)reference.Attribute("Include") ?? "")
        || !"all".Equals(((string?)reference.Attribute("PrivateAssets")
                          ?? reference.Elements().FirstOrDefault(x => x.Name.LocalName == "PrivateAssets")?.Value)?.Trim(),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>The .csproj, and the files that MSBuild reads along with it, as far up as the repository.</summary>
    public IEnumerable<string> ReadBy()
    {
        yield return Csproj;
        for (var at = Folder; at is not null; at = Path.GetDirectoryName(at))
        {
            foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
                if (File.Exists(Path.Combine(at, name))) yield return Path.Combine(at, name);
            if (Path.Exists(Path.Combine(at, ".git"))) yield break;
        }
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
            var made = Made(temporary);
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

    private string Made(string folder)
    {
        var made = Directory.GetFiles(folder, "*.nupkg")
            .Where(f => !f.EndsWith(".symbols.nupkg", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).ToArray();
        if (made is [var one]) return one;
        var name = Path.GetFileName(Csproj);
        throw new PackageException(made.Length == 0
            ? $"dotnet pack made no package from {name}"
            : $"dotnet pack made more than one package from {name}: {string.Join(", ", made.Select(Path.GetFileName))}")
        {
            Hint = made.Length == 0
                ? $"Check that {name} is a class library, and does not set IsPackable to false."
                : "Set GeneratePackageOnBuild to false in the projects that it refers to."
        };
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
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (_, bytes) in held) hash.AppendData(bytes);
        var folder = Path.Combine(Packages.Cache(), "library", Convert.ToHexString(hash.GetHashAndReset())[..24]);
        var assemblies = held.Select(h =>
        {
            var to = Path.Combine(folder, h.Name);
            PackagePath.Write(to, h.Bytes);
            return to;
        }).ToArray();

        var (id, version) = (Said("id"), Said("version"));
        var all = Dependencies(metadata, chosen.Key);
        // The host has lispish.abstractions loaded, so it is not restored, only held to the version that is running.
        Packages.RefuseLaterAbstractions(
            all.FirstOrDefault(d => Packages.IsAbstractions(d.Id)).Version, $"{id} {version}", id);
        var dependencies = all.Where(d => !Packages.IsAbstractions(d.Id)).ToArray();
        var library = PackageLibrary.Read(id, version, [.. dependencies.Select(d => d.Id)], assemblies);
        return (library, assemblies, dependencies);
    }

    // How well a folder of a package suits the .NET that is running, or null if it does not.
    internal static (int, Version)? Rank(string framework) =>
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
