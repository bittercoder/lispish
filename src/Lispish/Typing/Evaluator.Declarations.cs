namespace Lispish;

// The .NET declarations of a session: the program's own, as they are run, over its packages' and Lispish's.
public sealed partial class Evaluator
{
    private readonly DeclarationSet _declaredMembers = new([]);

    // The texts whose declare-dotnet-assembly leaves them out.
    private readonly HashSet<SourceText> _declaredForOthers = new(ReferenceEqualityComparer.Instance);

    internal void UsePackages(PackageScope packages) => _packages = packages;

    internal void EvalDeclareDotnet(List form, Environment env)
    {
        var declaration = DotNetDeclaration.Read(form);
        // What a package declares is read from the package, so that it is not taken for the program's own.
        if (PackagePath.Is(form.Position.File)) return;
        if (SourceStore.Find(form.Position) is { } source && _declaredForOthers.Contains(source)) return;
        _declaredMembers.Add(declaration.Lines(written => NamedDotNetType(written, env)));
    }

    internal void EvalDeclareDotnetAssembly(List form)
    {
        if (DotNetDeclaration.Assembly(form).Holds) return;
        if (SourceStore.Find(form.Position) is { } source) _declaredForOthers.Add(source);
    }

    // A .NET type as it is written in a declaration, with the names that are imported there.
    internal static Type? NamedDotNetType(string written, Environment env)
    {
        return DotNetDeclarations.Named(ExpandAliases(written, env));
    }

    private DotNetDeclarations Declarations(
        DeclarationSet? program = null, IEnumerable<PackageLibrary>? libraries = null, IReadOnlySet<string>? trusted = null) =>
        new(program ?? _declaredMembers,
            [.. (libraries ?? _packages.All).Select(l => (l.Id, DotNetDeclarations.OfPackage(l)))], trusted);
}
