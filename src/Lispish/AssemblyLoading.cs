using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;

namespace Lispish;

/// <summary>Which assembly load context the .NET types that an evaluator makes are loaded in.</summary>
public enum AssemblyLoadContextKind
{
    /// <summary>A context of the evaluator's own, whose types are unloaded after it is disposed.</summary>
    Collectible,

    /// <summary>
    /// .NET's default context, whose types last as long as the process. It is needed by tools that compile code
    /// against them at run time, as Wolverine does for endpoints.
    /// </summary>
    Default
}

/// <summary>The collectible context that the types of one evaluator are loaded in.</summary>
internal sealed class CollectibleTypes() : AssemblyLoadContext("lispish", isCollectible: true)
{
    // Another evaluator's types may be used by these, when a host passes them from one to the other.
    protected override Assembly? Load(AssemblyName assemblyName) => All.OfType<CollectibleTypes>()
        .SelectMany(context => context.Assemblies)
        .FirstOrDefault(assembly => assembly.GetName().Name == assemblyName.Name);

    // .NET doesn't let an assembly that stays refer to one that may be unloaded, and says so obscurely.
    public static void RequireNoneUsedBy(string path)
    {
        var collectible = All.OfType<CollectibleTypes>()
            .SelectMany(context => context.Assemblies)
            .Select(assembly => assembly.GetName().Name)
            .ToHashSet(StringComparer.Ordinal);

        using var stream = File.OpenRead(path);
        using var file = new PEReader(stream);
        var reader = file.GetMetadataReader();
        foreach (var handle in reader.TypeReferences)
        {
            var type = reader.GetTypeReference(handle);
            if (type.ResolutionScope.Kind != HandleKind.AssemblyReference) continue;
            var assembly = reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
            if (collectible.Contains(reader.GetString(assembly.Name)))
                throw CannotUse(reader.GetString(type.Name));
        }
    }

    public static EvalException CannotUse(string type) => new(
        $"{type} is in a collectible assembly load context, so a type in the default assembly load context cannot use it",
        default);
}
