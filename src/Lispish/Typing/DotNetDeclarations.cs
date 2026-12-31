using System.Reflection;

namespace Lispish;

/// <summary>What one line of a <c>declare-dotnet</c> says: of a whole type, a member, or one overload of it.</summary>
/// <param name="Effect">"pure", "reads" or "effects"; null where the line says nothing of it.</param>
/// <param name="Of">The parameter whose function's effect the member has besides.</param>
internal sealed record MemberLine(
    Type Type, string? Member, IReadOnlyList<(string Name, string? Type)>? Parameters, string? Effect, string? Of);

/// <summary>What is declared of a member, over the overloads that a call may pick.</summary>
/// <param name="Effect">The most cautious of "pure", "reads" and "effects".</param>
/// <param name="Calls">The places of the arguments that the member may call.</param>
internal sealed record Declared(string Effect, IReadOnlyList<int> Calls)
{
    private int Caution => Effect == "pure" ? 0 : Effect == "reads" ? 1 : 2;

    public Declared With(Declared other) =>
        new(Caution >= other.Caution ? Effect : other.Effect, [.. Calls.Union(other.Calls)]);
}

/// <summary>The lines of one source of declarations: a program, a package or Lispish itself.</summary>
internal sealed class DeclarationSet
{
    private readonly Dictionary<Type, System.Collections.Generic.List<MemberLine>> _types = [];

    public DeclarationSet(IEnumerable<MemberLine> lines) => Add(lines);

    public IEnumerable<MemberLine> Lines => _types.Values.SelectMany(l => l);

    /// <summary>Takes in lines, each in place of an earlier one of the same type, member and parameters.</summary>
    public void Add(IEnumerable<MemberLine> lines)
    {
        foreach (var line in lines)
        {
            if (!_types.TryGetValue(line.Type, out var held)) _types.Add(line.Type, held = []);
            held.RemoveAll(other => other.Member == line.Member && SameParameters(other, line));
            held.Add(line);
        }
    }

    public bool HasCollectibleTypes => _types.Keys.Any(t => t.IsCollectible);

    private static bool SameParameters(MemberLine one, MemberLine other) =>
        one.Parameters is null || other.Parameters is null
            ? one.Parameters is null && other.Parameters is null
            : one.Parameters.SequenceEqual(other.Parameters);

    /// <summary>What this source says of one overload of a member, or of a property or field where that is null.</summary>
    public Declared? On(Type type, string member, ParameterInfo[]? parameters)
    {
        if (!_types.TryGetValue(type, out var held)) return null;
        var line = (parameters is null
                       ? null
                       : held.LastOrDefault(l => l.Member == member && l.Parameters is not null && Matches(l.Parameters, parameters)))
                   ?? held.LastOrDefault(l => l.Member == member && l.Parameters is null)
                   ?? held.LastOrDefault(l => l.Member is null);
        if (line?.Effect is not { } effect) return null;
        // What a member is handed to call is looked at, whether or not the line says so.
        var calls = Enumerable.Range(0, parameters?.Length ?? 0).Where(i =>
            typeof(Delegate).IsAssignableFrom(parameters![i].ParameterType) || parameters[i].Name == line.Of);
        return new Declared(effect, [.. calls]);
    }

    internal static bool Matches(IReadOnlyList<(string Name, string? Type)> written, ParameterInfo[] parameters) =>
        written.Count == parameters.Length
        && written.Zip(parameters).All(p => p.First.Name == p.Second.Name
            && (p.First.Type is null || IsOfType(p.Second.ParameterType, p.First.Type)));

    // A type that is written is the parameter's by its full name, or else by its own name, as Int32 and T are.
    private static bool IsOfType(Type parameter, string written) =>
        DotNetDeclarations.Named(written) is { } named
            ? DotNetDeclarations.Definition(parameter) == DotNetDeclarations.Definition(named)
            : parameter.Name == written;
}

/// <summary>
/// The declarations that code is judged by: the program's, then its packages', then Lispish's own. A claim of the
/// program's, or of a package that the person has not trusted, never lets an editor run a member.
/// </summary>
internal sealed class DotNetDeclarations(
    DeclarationSet program, IReadOnlyList<(string Id, DeclarationSet Set)> packages, IReadOnlySet<string>? trusted = null)
{
    /// <summary>
    /// What is said of a member called with a number of arguments, or named where that is null. Null where an overload
    /// that may be picked is not covered.
    /// </summary>
    public Declared? Of(Type type, string member, int? arguments) =>
        Over(type, member, arguments, parameters =>
            program.On(type, member, parameters) ?? Packaged(type, member, parameters, packages)
            ?? BuiltIn.Value.On(type, member, parameters));

    /// <summary>Whether an editor may run the member: it is pure by every account, and by one that it may believe.</summary>
    public bool MayRun(Type type, string member, int? arguments) =>
        Of(type, member, arguments)?.Effect == "pure"
        && Over(type, member, arguments, parameters =>
                Packaged(type, member, parameters, packages.Where(p => trusted?.Contains(p.Id) == true))
                ?? BuiltIn.Value.On(type, member, parameters))?.Effect == "pure";

    private static Declared? Packaged(
        Type type, string member, ParameterInfo[]? parameters, IEnumerable<(string Id, DeclarationSet Set)> among) =>
        Most(among.Select(p => p.Set.On(type, member, parameters)));

    // Each overload that may be picked is answered for on its own, so that a line for one of them is not lost.
    private static Declared? Over(
        Type type, string member, int? arguments, Func<ParameterInfo[]?, Declared?> said)
    {
        var overloads = Overloads(type, member);
        if (overloads.Length == 0) return said(null);
        Declared? found = null;
        foreach (var parameters in overloads.Select(o => o.GetParameters()))
        {
            if (arguments is { } count && !Takes(parameters, count)) continue;
            if (said(parameters) is not { } here) return null;
            found = found is null ? here : found.With(here);
        }

        return found;
    }

    internal static bool Takes(ParameterInfo[] parameters, int count)
    {
        var required = parameters.Count(p => !p.IsOptional && !p.IsDefined(typeof(ParamArrayAttribute)));
        return count >= required
               && (count <= parameters.Length || parameters is [.., var last] && last.IsDefined(typeof(ParamArrayAttribute)));
    }

    // The methods of a name, or the constructors, which are written new.
    internal static MethodBase[] Overloads(Type type, string name) =>
        name == "new"
            ? type.GetConstructors()
            : [.. type.GetMember(name, Declarable).OfType<MethodInfo>().Where(m => !m.IsSpecialName)];

    private const BindingFlags Declarable = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static
                                            | BindingFlags.FlattenHierarchy;

    // The names that a (member name ...) can be of, other than new.
    internal static IEnumerable<string> MemberNames(Type type) => type.GetMembers(Declarable)
        .Where(m => m is not ConstructorInfo && !(m is MethodInfo { IsSpecialName: true }))
        .Select(m => m.Name)
        .Distinct();

    /// <summary>The packages that say different things of a member, where the program says nothing of it.</summary>
    public (string[] Packages, string Effect)? Disagreement(Type type, string member)
    {
        if (Over(type, member, null, parameters => program.On(type, member, parameters)) is not null) return null;
        var said = packages
            .Select(p => (p.Id, Said: Over(type, member, null, parameters => p.Set.On(type, member, parameters))))
            .Where(p => p.Said is not null).ToArray();
        if (said.Select(p => p.Said!.Effect).Distinct().Count() < 2) return null;
        return ([.. said.Select(p => p.Id)], Most(said.Select(p => p.Said))!.Effect);
    }

    private static Declared? Most(IEnumerable<Declared?> said) =>
        said.OfType<Declared>().Aggregate((Declared?)null, (all, one) => all is null ? one : all.With(one));

    // A type by its full name; a generic one with any arguments, such as List<T>, as its definition.
    internal static Type? Named(string written) =>
        DotNet.FindTypeOrNull(written)
        ?? (TypeNames.TrySplitGeneric(written, out var definition, out _) ? DotNet.FindTypeOrNull(definition) : null);

    // The type that declarations are kept by: a generic type's definition.
    internal static Type Definition(Type type) => type.IsGenericType ? type.GetGenericTypeDefinition() : type;

    internal static readonly Lazy<DeclarationSet> BuiltIn = new(() =>
    {
        using var stream = typeof(DotNetDeclarations).Assembly.GetManifestResourceStream("Lispish.DotNet.lsp")!;
        using var reader = new StreamReader(stream);
        return new DeclarationSet(Read(Parser.ParseAll(reader.ReadToEnd()), Named));
    });

    /// <summary>
    /// The lines that the declarations among the forms of a file give. A line of a type or member that is not there
    /// is passed over, as is the whole file where an assembly it describes is of another version.
    /// </summary>
    internal static IReadOnlyList<MemberLine> Read(IEnumerable<SExprBase> forms, Func<string, Type?> named)
    {
        var lines = new System.Collections.Generic.List<MemberLine>();
        foreach (var form in forms.OfType<List>())
        {
            if (form is not { IsEmpty: false, First: Symbol { Name: var head } }) continue;
            try
            {
                // As when the file is run, it covers what follows it.
                if (head == "declare-dotnet-assembly" && !DotNetDeclaration.Assembly(form).Holds) break;
                if (head == "declare-dotnet") lines.AddRange(DotNetDeclaration.Read(form).Lines(named));
            }
            // What is written wrongly is reported where it is run or checked.
            catch (EvalException)
            {
            }
        }

        return lines;
    }

    private sealed record Resolved(int Assemblies, DeclarationSet Set);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PackageLibrary, Resolved> OfPackages = new();

    internal static DeclarationSet OfPackage(PackageLibrary library)
    {
        // A type is found only once its assembly is loaded, so what was found is good until another is.
        var assemblies = DotNet.AssembliesLoaded;
        if (OfPackages.TryGetValue(library, out var known) && known.Assemblies == assemblies) return known.Set;
        var set = new DeclarationSet([]);
        foreach (var text in library.Files.Values.Where(t => t.Contains("declare-dotnet", StringComparison.Ordinal)))
        {
            try
            {
                set.Add(Read(Parser.ParseAll(text), Named));
            }
            catch (ParseException)
            {
            }
        }

        // What may be unloaded is not kept.
        if (!set.HasCollectibleTypes) OfPackages.AddOrUpdate(library, new Resolved(assemblies, set));
        return set;
    }
}
