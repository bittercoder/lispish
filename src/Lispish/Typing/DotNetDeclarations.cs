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

    public DeclarationSet(DeclarationSet other) => Add(other._types.Values.SelectMany(l => l));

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

    private static bool SameParameters(MemberLine one, MemberLine other) =>
        one.Parameters is null || other.Parameters is null
            ? one.Parameters is null && other.Parameters is null
            : one.Parameters.SequenceEqual(other.Parameters);

    /// <summary>
    /// What this source says of a member called with a number of arguments, or read where that is null. Null where
    /// an overload that may be picked is not covered.
    /// </summary>
    public Declared? Of(Type type, string member, int? arguments)
    {
        if (!_types.TryGetValue(type, out var held)) return null;
        var whole = held.LastOrDefault(l => l.Member is null);
        var lines = held.Where(l => l.Member == member).ToArray();
        var plain = lines.LastOrDefault(l => l.Parameters is null) ?? whole;
        var methods = DotNetDeclarations.Methods(type, member);
        if (methods.Length == 0)
            return plain?.Effect is { } effect ? new Declared(effect, []) : null;

        Declared? found = null;
        foreach (var method in methods)
        {
            var parameters = method.GetParameters();
            if (arguments is { } count && !Takes(parameters, count)) continue;
            var line = lines.LastOrDefault(l => l.Parameters is not null && Matches(l.Parameters, parameters)) ?? plain;
            if (line?.Effect is not { } effect) return null;
            // What a member is handed to call is looked at, whether or not the line says so.
            var calls = Enumerable.Range(0, parameters.Length)
                .Where(i => typeof(Delegate).IsAssignableFrom(parameters[i].ParameterType) || parameters[i].Name == line.Of);
            var here = new Declared(effect, [.. calls]);
            found = found is null ? here : found.With(here);
        }

        return found;
    }

    private static bool Takes(ParameterInfo[] parameters, int count)
    {
        var required = parameters.Count(p => !p.IsOptional && !p.IsDefined(typeof(ParamArrayAttribute)));
        return count >= required
               && (count <= parameters.Length || parameters is [.., var last] && last.IsDefined(typeof(ParamArrayAttribute)));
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
    /// <summary>What is said of a member; null if nothing is.</summary>
    public Declared? Of(Type type, string member, int? arguments) =>
        program.Of(type, member, arguments)
        ?? Most(packages.Select(p => p.Set.Of(type, member, arguments)))
        ?? BuiltIn.Value.Of(type, member, arguments);

    /// <summary>Whether an editor may run the member: it is pure by every account, and by one that it may believe.</summary>
    public bool MayRun(Type type, string member, int? arguments) =>
        Of(type, member, arguments)?.Effect == "pure"
        && (Most(packages.Where(p => trusted?.Contains(p.Id) == true).Select(p => p.Set.Of(type, member, arguments)))
            ?? BuiltIn.Value.Of(type, member, arguments))?.Effect == "pure";

    /// <summary>The packages that say different things of a member, where the program says nothing of it.</summary>
    public (string[] Packages, string Effect)? Disagreement(Type type, string member)
    {
        if (program.Of(type, member, null) is not null) return null;
        var said = packages.Select(p => (p.Id, Said: p.Set.Of(type, member, null))).Where(p => p.Said is not null).ToArray();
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

    internal static MethodInfo[] Methods(Type type, string name) =>
    [
        .. type.GetMember(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .OfType<MethodInfo>().Where(m => !m.IsSpecialName)
    ];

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
                if (head == "declare-dotnet-assembly" && !DotNetDeclaration.Assembly(form).Holds) return [];
                if (head == "declare-dotnet") lines.AddRange(DotNetDeclaration.Read(form).Lines(named));
            }
            // What is written wrongly is reported where it is run or checked.
            catch (EvalException)
            {
            }
        }

        return lines;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PackageLibrary, DeclarationSet> OfPackages = new();

    internal static DeclarationSet OfPackage(PackageLibrary library) => OfPackages.GetValue(library, static found =>
    {
        var set = new DeclarationSet([]);
        foreach (var text in found.Files.Values.Where(t => t.Contains("declare-dotnet", StringComparison.Ordinal)))
        {
            try
            {
                set.Add(Read(Parser.ParseAll(text), Named));
            }
            catch (ParseException)
            {
            }
        }

        return set;
    });
}
