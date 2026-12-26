namespace Lispish;

// What the packages that a program references give it: the modules that it can require, and extensions.
public sealed partial class Evaluator
{
    private sealed record ReferencedPackages(
        IReadOnlyDictionary<string, PackageLibrary> Direct, IReadOnlyDictionary<string, PackageLibrary> All);

    // Replaced whole under the lock, so that it can be read without it.
    private volatile ReferencedPackages _packages = new(
        new Dictionary<string, PackageLibrary>(StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, PackageLibrary>(StringComparer.OrdinalIgnoreCase));

    private readonly HashSet<string> _packageExtensions = new(StringComparer.Ordinal);
    private readonly Lock _referencing = new();

    /// <summary>
    /// Gives the program what packages that have been added give Lispish. Their modules can be required, and their
    /// extensions and those of what they depend on are used.
    /// </summary>
    /// <exception cref="PackageException">
    /// Two of them have a module of one name, or an extension cannot be used.
    /// </exception>
    internal void ReferencePackages(IReadOnlyList<string> ids)
    {
        lock (_referencing)
        {
            var all = new Dictionary<string, PackageLibrary>(_packages.All, StringComparer.OrdinalIgnoreCase);
            var direct = new Dictionary<string, PackageLibrary>(_packages.Direct, StringComparer.OrdinalIgnoreCase);
            var added = Packages.Closure(ids);
            foreach (var library in added)
            {
                all[library.Id] = library;
                if (!ids.Contains(library.Id, StringComparer.OrdinalIgnoreCase) || direct.ContainsKey(library.Id))
                    continue;
                foreach (var module in library.Modules)
                    if (direct.Values.FirstOrDefault(other => other.ModuleFile(module) is not null) is { } other)
                        throw new PackageException($"{other.Named} and {library.Named} both have the module {module}")
                        {
                            Hint = "List only one of them."
                        };
                direct[library.Id] = library;
            }

            _packages = new(direct, all);
            foreach (var library in added)
                foreach (var extension in library.Extensions)
                    UseExtension(library, extension);
        }
    }

    private void UseExtension(PackageLibrary library, string typeName)
    {
        if (!_packageExtensions.Add(typeName)) return;
        var type = Type.GetType(typeName, throwOnError: false);
        // The class without its namespace, which the package's name says enough of.
        var shown = typeName.Split(',')[0].Split('.', '+')[^1];
        var author = $"Ask for another version of {library.Id}, or ask its author to put this right.";
        if (type is null || !typeof(ILispishExtension).IsAssignableFrom(type)
            || type.GetConstructor(Type.EmptyTypes) is null)
            throw new PackageException(
                $"{library.Named} names {shown} as an extension, which is not a class that implements ILispishExtension "
                + "and has a public constructor that takes nothing")
            {
                Hint = author
            };

        ILispishExtension? extension = null;
        Exception? failed = null;
        try
        {
            extension = (ILispishExtension)Activator.CreateInstance(type)!;
            if (!IsReservedExtension(extension.Name)) Use(extension);
        }
        catch (Exception e)
        {
            failed = e is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : e;
        }

        // Thrown outside the catch, so that this is where each is seen to be raised from.
        if (failed is not null)
        {
            var said = failed is EvalException own ? own.Detail : failed.Message;
            throw new PackageException($"the extension {shown} of {library.Named} could not be used: {said}", failed)
            {
                Hint = author
            };
        }

        if (IsReservedExtension(extension!.Name))
            throw new PackageException(
                $"{library.Named} has an extension named {extension.Name}, and lispish. names are reserved for Lispish")
            {
                Hint = author
            };
    }

    private static bool IsReservedExtension(string? name) => name == "lispish" || Libraries.IsReserved(name ?? "");

    /// <summary>The names of the modules that the program's packages give it.</summary>
    internal IEnumerable<string> PackageModuleNames => _packages.Direct.Values.SelectMany(l => l.Modules);

    /// <summary>
    /// The file of a module of a package, for code at a path. Code in a package sees that package and what it depends on,
    /// and the program's own code sees the packages that it references.
    /// </summary>
    internal string? PackageModule(string module, string? from)
    {
        var packages = _packages;
        var seen = PackagePath.Is(from)
            ? Packages.Closure([PackagePath.Split(from!).Id], packages.All.GetValueOrDefault)
            : (IEnumerable<PackageLibrary>)packages.Direct.Values;
        return seen.Select(library => library.ModuleFile(module)).FirstOrDefault(file => file is not null);
    }

    /// <summary>A package that is only depended on and has a module, so that the program could list it.</summary>
    internal PackageLibrary? UnlistedPackageOf(string module) =>
        _packages.All.Values.FirstOrDefault(library => library.ModuleFile(module) is not null);
}
