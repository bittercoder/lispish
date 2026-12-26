namespace Lispish;

// What the packages that a program references give it: the modules that it can require, and extensions.
public sealed partial class Evaluator
{
    // Replaced whole under the lock, so that it can be read without it.
    private volatile PackageScope _packages = PackageScope.Empty;

    // Each extension that has been tried, with why it could not be used if it could not.
    private readonly Dictionary<string, PackageException?> _packageExtensions = new(StringComparer.Ordinal);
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
            var added = Packages.Closure(ids);
            _packages = _packages.With(added, ids);
            foreach (var library in added)
                foreach (var extension in library.Extensions)
                    UseExtension(library, extension.Type);
        }
    }

    private void UseExtension(PackageLibrary library, string typeName)
    {
        if (_packageExtensions.TryGetValue(typeName, out var refused))
        {
            // Asked for again, it is no more usable than it was.
            if (refused is not null) throw refused;
            return;
        }

        // Set before it registers, which may itself ask for packages.
        _packageExtensions[typeName] = null;
        try
        {
            Make(library, typeName);
        }
        catch (PackageException e)
        {
            _packageExtensions[typeName] = e;
            throw;
        }
    }

    private void Make(PackageLibrary library, string typeName)
    {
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

        Exception? failed = null;
        try
        {
            Use((ILispishExtension)Activator.CreateInstance(type)!, library);
        }
        catch (Exception e)
        {
            failed = e is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : e;
        }

        if (failed is null) return;
        // Thrown outside the catch, so that this is where it is seen to be raised from.
        var said = failed is EvalException own ? own.Detail : failed.Message;
        throw new PackageException($"the extension {shown} of {library.Named} could not be used: {said}", failed)
        {
            Hint = author
        };
    }

    /// <summary>The path of the file of a package's module, for code at a path.</summary>
    internal string? PackageModule(string module, string? from) => _packages.Resolve(module, from);

    internal bool HasPackageFile(string path, string? from) => _packages.Has(path, from);

    /// <summary>A package that is only depended on and has a module.</summary>
    internal PackageLibrary? UnlistedPackageOf(string module) => _packages.Unlisted(module);
}
