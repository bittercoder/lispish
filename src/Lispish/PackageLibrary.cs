using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

namespace Lispish;

/// <summary>
/// What a package gives Lispish: the .lsp files that its assemblies hold as resources named <c>lispish/...</c>, and the
/// extensions that they name with <see cref="LispishExtensionAttribute"/>. It is read from the assemblies' metadata, so
/// that reading it runs none of their code.
/// </summary>
/// <param name="Files">The text of each file, by its path under <c>lispish/</c>.</param>
/// <param name="Extensions">The extensions that its assemblies name.</param>
/// <param name="Requires">The earliest version of Lispish that it says it runs on, or null.</param>
internal sealed record PackageLibrary(
    string Id, string Version, IReadOnlyList<string> DependsOn, IReadOnlyDictionary<string, string> Files,
    IReadOnlyList<PackageExtension> Extensions, string? Requires)
{
    // Every package that has been read, for the text of its files to be found by their paths. One that is read again,
    // as after it was rebuilt, takes the place of what was read before.
    private static readonly ConcurrentDictionary<(string Id, string Version), PackageLibrary> Known = new();

    /// <summary>The package of this id and version that was read last, or null.</summary>
    public static PackageLibrary? Find(string id, string version) =>
        Known.GetValueOrDefault((id.ToUpperInvariant(), version));

    /// <summary>What the name of a resource that holds a file of a library starts with.</summary>
    public const string ResourceFolder = "lispish/";

    // What a csproj names as metadata to say which Lispish a library needs.
    private const string RequiresKey = "Lispish";

    /// <summary>What a message calls it.</summary>
    public string Named => $"{Id} {Version}";

    public string PathOf(string file) => PackagePath.Of(Id, Version, file);

    /// <summary>The path of the file that a module's name stands for, if the package has it.</summary>
    public string? ModuleFile(string module) =>
        ModuleNames.ToFile(module) is var file && Files.ContainsKey(file) ? PathOf(file) : null;

    /// <summary>The modules that a require can name.</summary>
    public IEnumerable<string> Modules => Files.Keys
        .Where(file => !Path.GetFileNameWithoutExtension(file).Contains('.'))
        .Select(ModuleNames.OfFile);

    /// <summary>Reads what the assemblies of a package give, and keeps it to be found by id and version.</summary>
    /// <exception cref="PackageException">What it gives is something that a package may not give.</exception>
    public static PackageLibrary Read(
        string id, string version, IReadOnlyList<string> dependsOn, IEnumerable<string> assemblies)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var extensions = new List<PackageExtension>();
        string? requires = null;
        foreach (var assembly in assemblies.Where(File.Exists))
            ReadAssembly(assembly, files, extensions, ref requires);

        var library = new PackageLibrary(id, version, dependsOn, files, extensions, requires);
        library.Check();
        Known[(id.ToUpperInvariant(), version)] = library;
        return library;
    }

    private void Check()
    {
        var fix = $"Ask for another version of {Id}, or ask its author to put this right.";
        foreach (var file in Files.Keys)
        {
            var parts = file.Split('/');
            // A colon could name a drive, and these are written to disk for an editor to open.
            if (parts.Any(p => p is "" or "." or ".." || p.Contains(':')))
                throw new PackageException($"{Named} has a file named {ResourceFolder}{file}, which is not a path")
                {
                    Hint = fix
                };
            if (IsReservedFile(file))
                throw new PackageException(
                    $"{Named} has the module {ModuleNames.OfFile(file)}, and names that start lispish. "
                    + "are reserved for the modules that ship with Lispish")
                {
                    Hint = fix
                };
            if (NameInPackage(Id, file) is { } instead)
            {
                throw new PackageException(IsDotted(file, instead)
                    ? $"{Named} has the file {ResourceFolder}{file}, and {Dotted(file, instead)}"
                    : $"{Named} has the module {ModuleNames.OfFile(file)}, and its modules are named after it: "
                      + NamingRule(Id))
                {
                    Hint = $"Ask the author of {Id} to {Rename(file, instead)}."
                };
            }
        }

        if (Requires is null) return;
        if (VersionRequirement.Parse(Requires) is not { } needed)
            throw new PackageException($"{Named} says that it needs Lispish \"{Requires}\", which is not a version")
            {
                Hint = fix
            };
        // Its author alone can change the source, where an old form fails and a comma that unquoted is silently ignored.
        if (Files.Count > 0 && needed.IsBefore(0, 6))
            throw new PackageException(
                $"{Named} was made for Lispish {Requires}, and Lispish 0.6 changed how code is written")
            {
                Hint = $"Ask for a version of {Id} made for Lispish 0.6. Its author runs lispish upgrade, changes what "
                       + "lispish check shows, and runs lispish pack."
            };
        if (needed.IsAfter(LispishVersion.Current))
            throw new PackageException($"{Named} needs Lispish {Requires}, and this is Lispish {LispishVersion.Current}")
            {
                Hint = $"Run it with Lispish {Requires} or later, or ask for an older version of {Id}."
            };
    }

    /// <summary>
    /// Null if a file of a package is of the module that the package is named for, or of one inside it, which leaves no
    /// two packages able to give one module unless one's id begins the other's. Otherwise the file to rename it to.
    /// </summary>
    public static string? NameInPackage(string id, string file)
    {
        // NuGet reads an id in either case, and module names are written in lower case.
        var prefix = id.ToLowerInvariant();
        var folder = prefix.Replace('.', '/');
        if (file == folder + ".lsp" || file.StartsWith(folder + "/", StringComparison.Ordinal)) return null;

        // What is left of the file's name, without what it shares with the id, goes under the package's folder.
        var parts = file[..^".lsp".Length].Split('/', '.');
        var shared = parts.Zip(prefix.Split('.'))
            .TakeWhile(p => p.First.Equals(p.Second, StringComparison.OrdinalIgnoreCase)).Count();
        return string.Join('/', parts.Skip(shared).Prepend(folder)) + ".lsp";
    }

    /// <summary>Whether a file of a package is of a module whose name only Lispish's own may have.</summary>
    public static bool IsReservedFile(string file)
    {
        var folder = file.IndexOf('/');
        return Libraries.IsReserved(folder < 0 ? file[..^".lsp".Length] : file[..folder] + ".");
    }

    /// <summary>What the modules of a package may be called.</summary>
    public static string NamingRule(string id) =>
        $"{id.ToLowerInvariant()}, or {id.ToLowerInvariant()}.something";

    /// <summary>Whether a file is in the wrong place only for having dots where its module has folders.</summary>
    public static bool IsDotted(string file, string instead) =>
        ModuleNames.OfFile(file) == ModuleNames.OfFile(instead);

    public static string Dotted(string file, string instead) =>
        $"a module's dots are folders: {ModuleNames.OfFile(file)} is read from {ResourceFolder}{instead}";

    /// <summary>What the author is to rename, for a file of a package that is not named after it.</summary>
    public static string Rename(string file, string instead) =>
        $"rename {ResourceFolder}{file} to {ResourceFolder}{instead}"
        + (IsDotted(file, instead) ? "" : $", and its module to {ModuleNames.OfFile(instead)}");

    // Of an assembly whose .lsp files are not wanted, such as a library's own, which are read from its folder.
    public static IReadOnlyList<PackageExtension> ExtensionsOf(string assembly)
    {
        var extensions = new List<PackageExtension>();
        string? requires = null;
        ReadAssembly(assembly, files: null, extensions, ref requires);
        return extensions;
    }

    private static void ReadAssembly(
        string path, SortedDictionary<string, string>? files, List<PackageExtension> extensions, ref string? requires)
    {
        using var image = new PEReader(File.OpenRead(path));
        if (!image.HasMetadata) return;
        var metadata = image.GetMetadataReader();
        if (!metadata.IsAssembly) return;

        foreach (var handle in files is null ? default : metadata.ManifestResources)
        {
            var resource = metadata.GetManifestResource(handle);
            if (!resource.Implementation.IsNil) continue;
            // MSBuild's %(RecursiveDir) ends each folder as this machine does.
            var name = metadata.GetString(resource.Name).Replace('\\', '/');
            if (!name.StartsWith(ResourceFolder, StringComparison.Ordinal)
                || !name.EndsWith(".lsp", StringComparison.Ordinal))
                continue;
            var data = image.GetSectionData(
                image.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress + (int)resource.Offset).GetReader();
            var bytes = data.ReadBytes(data.ReadInt32());
            using var text = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
            files![name[ResourceFolder.Length..]] = text.ReadToEnd();
        }

        var own = metadata.GetString(metadata.GetAssemblyDefinition().Name);
        foreach (var handle in metadata.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = metadata.GetCustomAttribute(handle);
            var (type, value) = (TypeOf(metadata, attribute), metadata.GetBlobReader(attribute.Value));
            if (type != typeof(LispishExtensionAttribute).FullName && type != typeof(AssemblyMetadataAttribute).FullName)
                continue;
            value.ReadUInt16(); // the start of every attribute's value
            if (type == typeof(LispishExtensionAttribute).FullName)
            {
                if (value.ReadSerializedString() is not { } named) continue;
                var adds = new List<string>();
                for (var left = value.ReadInt32(); left > 0; left--)
                    if (value.ReadSerializedString() is { } name) adds.Add(name);
                // A type of the assembly itself is written without its name.
                extensions.Add(new PackageExtension(
                    TypeName.Parse(named).AssemblyName is null ? $"{named}, {own}" : named, adds));
            }
            else if (value.ReadSerializedString() == RequiresKey)
                requires = value.ReadSerializedString();
        }
    }

    // The full name of an attribute that another assembly declares, or null.
    private static string? TypeOf(MetadataReader metadata, CustomAttribute attribute)
    {
        if (attribute.Constructor.Kind != HandleKind.MemberReference) return null;
        var parent = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
        if (parent.Kind != HandleKind.TypeReference) return null;
        var type = metadata.GetTypeReference((TypeReferenceHandle)parent);
        return $"{metadata.GetString(type.Namespace)}.{metadata.GetString(type.Name)}";
    }
}

/// <summary>An extension that a package names.</summary>
/// <param name="Type">The assembly-qualified name of its class.</param>
/// <param name="Adds">The names that the package says it adds, which may be none.</param>
internal sealed record PackageExtension(string Type, IReadOnlyList<string> Adds);
