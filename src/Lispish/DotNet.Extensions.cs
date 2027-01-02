using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Lispish;

// Finds the extension methods that .Name can call: those of System.Linq, and of the namespaces that were imported.
internal static partial class DotNet
{
    private const string Linq = "System.Linq";

    // The extension methods of each namespace by name. Finding them means looking at every type, so they are kept,
    // until an assembly loaded later might have added to them. Those of an assembly that may be unloaded are not, as
    // that would keep it loaded: only which assemblies to look in is, and weakly.
    private static volatile ConcurrentDictionary<string, Lazy<ExtensionIndex>> _extensions = new();

    // Those of an assembly that may be unloaded, by namespace, which go when it does.
    private static readonly ConditionalWeakTable<Assembly, ConcurrentDictionary<string, ILookup<string, MethodInfo>>>
        OthersByAssembly = new();

    private sealed record ExtensionIndex(ILookup<string, MethodInfo> Kept, WeakReference<Assembly>[] Others)
    {
        public IEnumerable<MethodInfo> Named(string space, string name) => Others.Length == 0
            ? Kept[name]
            : Kept[name].Concat(Others.SelectMany(other => other.TryGetTarget(out var assembly)
                ? OthersByAssembly.GetOrCreateValue(assembly)
                    .GetOrAdd(space, s => ExtensionMethods(ExportedTypes(assembly), s).ToLookup(m => m.Name, StringComparer.Ordinal))[name]
                : []));
    }

    internal static MethodBase[] Extensions(string name, string[] imports)
    {
        LoadFramework(); // before the cache is chosen, as loading assemblies replaces it
        var cache = _extensions;
        return imports.Prepend(Linq)
            .Distinct()
            .SelectMany(space => cache.GetOrAdd(space, s => new(() => IndexExtensions(s))).Value.Named(space, name))
            .ToArray<MethodBase>();
    }

    private static ExtensionIndex IndexExtensions(string space)
    {
        var methods = ExtensionMethods(PublicTypes(), space).ToList();
        return new(
            methods.Where(m => !m.IsCollectible).ToLookup(m => m.Name, StringComparer.Ordinal),
            methods.Where(m => m.IsCollectible)
                .Select(m => m.Module.Assembly)
                .Distinct()
                .Select(assembly => new WeakReference<Assembly>(assembly))
                .ToArray());
    }

    private static IEnumerable<MethodInfo> ExtensionMethods(IEnumerable<Type> types, string space) => types
        .Where(t => t.Namespace == space && t.IsDefined(typeof(ExtensionAttribute), false))
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
        .Where(m => m.IsDefined(typeof(ExtensionAttribute), false));

    // The extension methods that can take the target and the arguments after it, and what to pass them. A nil target
    // is the empty list where a collection is wanted, and null where one is not.
    private static (System.Collections.Generic.List<Candidate> Candidates, SExprBase[] Arguments) ApplicableExtensions(
        MethodBase[] extensions, SExprBase[] args, Type[]? typeArguments)
    {
        if (args[0] is NilValue)
        {
            SExprBase[] emptied = [List.Empty, .. args[1..]];
            var taken = Applicable(extensions, emptied, typeArguments, emptyTarget: true);
            if (taken.Count > 0) return (taken, emptied);
        }

        var empty = args[0] is List { IsEmpty: true };
        return (Applicable(extensions, args, typeArguments, empty), args);
    }
}
