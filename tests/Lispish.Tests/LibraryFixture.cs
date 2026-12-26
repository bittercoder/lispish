using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lispish.Tests;

/// <summary>A package of a Lispish library, as a test describes it.</summary>
/// <param name="Files">The .lsp files, by their paths under <c>lispish/</c>.</param>
internal sealed record TestLibrary(string Id, IReadOnlyDictionary<string, string> Files)
{
    public string Version { get; init; } = "1.0.0";
    public IReadOnlyList<string> Needs { get; init; } = [];
    public IReadOnlyList<Type> Extensions { get; init; } = [];
    /// <summary>The names that the attribute of each extension lists.</summary>
    public IReadOnlyList<string> Adds { get; init; } = [];
    public string? Lispish { get; init; }
}

/// <summary>
/// Writes what <c>lispish restore</c> leaves in a project that uses some libraries, without running dotnet. The
/// assemblies hold only resources and assembly attributes.
/// </summary>
internal static class LibraryFixture
{
    public static void Restored(string project, IReadOnlyList<(string Id, string Version)> listed,
        params TestLibrary[] libraries)
    {
        var folder = Path.Combine(project, ".lispish", "packages");
        Directory.CreateDirectory(folder);
        var targets = new JsonObject();
        var described = new JsonObject();
        foreach (var library in libraries)
        {
            Write(Path.Combine(folder, library.Id + ".dll"), library);
            var needs = new JsonObject();
            foreach (var need in library.Needs) needs[need] = libraries.First(l => l.Id == need).Version;
            var entry = new JsonObject { ["runtime"] = new JsonObject { [$"lib/net10.0/{library.Id}.dll"] = new JsonObject() } };
            if (needs.Count > 0) entry["dependencies"] = needs;
            targets[$"{library.Id}/{library.Version}"] = entry;
            described[$"{library.Id}/{library.Version}"] = new JsonObject
            {
                ["type"] = "package", ["sha512"] = "", ["path"] = $"{library.Id.ToLowerInvariant()}/{library.Version}",
                ["serviceable"] = true
            };
        }

        var framework = $".NETCoreApp,Version=v{System.Environment.Version.Major}.0";
        File.WriteAllText(Path.Combine(folder, "Packages.deps.json"), new JsonObject
        {
            ["runtimeTarget"] = new JsonObject { ["name"] = framework },
            ["targets"] = new JsonObject { [framework] = targets },
            ["libraries"] = described
        }.ToJsonString());
        File.WriteAllText(Path.Combine(folder, Packages.MainAssembly), "");

        var lockFile = Path.Combine(project, "lispish.lock.json");
        if (!File.Exists(lockFile)) File.WriteAllText(lockFile, "{}\n");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            File.ReadAllText(lockFile).ReplaceLineEndings("\n"))));
        File.WriteAllText(Path.Combine(folder, "restored.json"), JsonSerializer.Serialize(new
        {
            Framework = Packages.Framework,
            Packages = listed.ToDictionary(p => p.Id, p => p.Version),
            Lock = hash
        }));
    }

    /// <summary>Writes what dotnet pack would of a library, with no assembly in it where asked.</summary>
    public static void Packed(string into, TestLibrary library, bool empty = false)
    {
        var assembly = Path.Combine(into, library.Id + ".dll");
        Write(assembly, library);
        using (var package = System.IO.Compression.ZipFile.Open(
                   Path.Combine(into, $"{library.Id}.{library.Version}.nupkg"), System.IO.Compression.ZipArchiveMode.Create))
        {
            if (!empty)
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(
                    package, assembly, $"lib/net10.0/{library.Id}.dll");
            using var nuspec = new StreamWriter(package.CreateEntry($"{library.Id}.nuspec").Open());
            nuspec.Write($"<package><metadata><id>{library.Id}</id><version>{library.Version}</version></metadata></package>");
        }

        File.Delete(assembly);
    }

    /// <summary>Writes the assembly that dotnet build would of a library.</summary>
    public static void Built(string assembly, TestLibrary library)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(assembly)!);
        Write(assembly, library);
    }

    private static void Write(string path, TestLibrary library)
    {
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString(library.Id + ".dll"), metadata.GetOrAddGuid(Guid.NewGuid()),
            default, default);
        var assembly = metadata.AddAssembly(metadata.GetOrAddString(library.Id), new Version(1, 0, 0, 0), default,
            default, 0, AssemblyHashAlgorithm.None);
        metadata.AddTypeDefinition(default, default, metadata.GetOrAddString("<Module>"), default,
            MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        var resources = new BlobBuilder();
        foreach (var (name, text) in library.Files)
        {
            resources.Align(8);
            var offset = resources.Count;
            var bytes = Encoding.UTF8.GetBytes(text);
            resources.WriteInt32(bytes.Length);
            resources.WriteBytes(bytes);
            metadata.AddManifestResource(ManifestResourceAttributes.Public,
                metadata.GetOrAddString("lispish/" + name), default, (uint)offset);
        }

        var runtime = metadata.AddAssemblyReference(metadata.GetOrAddString("System.Runtime"), new Version(10, 0, 0, 0),
            default, default, 0, default);
        void Attribute(string space, string type, Action<ParametersEncoder> parameters, int count,
            Action<BlobBuilder> arguments)
        {
            var reference = metadata.AddTypeReference(runtime, metadata.GetOrAddString(space),
                metadata.GetOrAddString(type));
            var signature = new BlobBuilder();
            new BlobEncoder(signature).MethodSignature(isInstanceMethod: true)
                .Parameters(count, returns => returns.Void(), parameters);
            var constructor = metadata.AddMemberReference(reference, metadata.GetOrAddString(".ctor"),
                metadata.GetOrAddBlob(signature));
            var value = new BlobBuilder();
            value.WriteUInt16(1);
            arguments(value);
            value.WriteUInt16(0);
            metadata.AddCustomAttribute(assembly, constructor, metadata.GetOrAddBlob(value));
        }

        if (library.Lispish is { } lispish)
            Attribute("System.Reflection", "AssemblyMetadataAttribute", p =>
            {
                p.AddParameter().Type().String();
                p.AddParameter().Type().String();
            }, 2, value =>
            {
                value.WriteSerializedString("Lispish");
                value.WriteSerializedString(lispish);
            });
        foreach (var extension in library.Extensions)
        {
            var systemType = metadata.AddTypeReference(runtime, metadata.GetOrAddString("System"),
                metadata.GetOrAddString("Type"));
            Attribute("Lispish", "LispishExtensionAttribute", p =>
            {
                p.AddParameter().Type().Type(systemType, isValueType: false);
                p.AddParameter().Type().SZArray().String();
            }, 2, value =>
            {
                value.WriteSerializedString(extension.AssemblyQualifiedName!);
                value.WriteInt32(library.Adds.Count);
                foreach (var name in library.Adds) value.WriteSerializedString(name);
            });
        }

        var image = new BlobBuilder();
        new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll),
            new MetadataRootBuilder(metadata), ilStream: new BlobBuilder(), managedResources: resources).Serialize(image);
        File.WriteAllBytes(path, image.ToArray());
    }
}
