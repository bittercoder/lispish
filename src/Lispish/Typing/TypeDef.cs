namespace Lispish;

internal enum TypeDefKind { Sum, Record, Choice }

/// <summary>A field of a case, with the type written for it, or <see cref="TypeExpr.Any"/>.</summary>
internal sealed record TypeField(string Name, TypeExpr Type);

/// <summary>One constructor of a sum, or the one of a record.</summary>
/// <param name="Name">The case's name, which is also a type.</param>
/// <param name="Fields">The fields in the order written.</param>
/// <param name="As">
/// The instance of the sum that the case makes, or null for the sum at its own parameters.
/// </param>
internal sealed record TypeCase(string Name, IReadOnlyList<TypeField> Fields, TypeExpr? As = null);

/// <summary>
/// The declaration of a sum (<c>defunion</c> of cases), a record (<c>defrecord</c>) or a choice between types
/// (<c>defunion</c> over .NET types, or <c>or</c>), as data. It is the same object whether it was read from the forms of a
/// file or made as they ran, and what analyses read about a type. What it declares is worked out when first asked for, so
/// that types may name each other.
/// </summary>
internal sealed class TypeDef : IEquatable<TypeDef>
{
    private readonly Lazy<IReadOnlyList<TypeCase>> _cases;
    private readonly Lazy<IReadOnlyList<TypeExpr>> _members;
    private string? _written;

    private TypeDef(TypeDefKind kind, string module, string name, IReadOnlyList<string> parameters,
        Func<IReadOnlyList<TypeCase>> cases, Func<IReadOnlyList<TypeExpr>> members)
    {
        (Kind, Module, Name, Parameters) = (kind, module, name, parameters);
        _cases = new(cases);
        _members = new(members);
    }

    public TypeDefKind Kind { get; }

    /// <summary>The <c>name?</c> that defunion made with a union of records, or null.</summary>
    public object? OwnTest { get; set; }

    /// <summary>The module that declares it, or "" outside any.</summary>
    public string Module { get; }

    /// <summary>The name without type parameters, or as written for a choice that has none.</summary>
    public string Name { get; }

    /// <summary>The names of the type parameters, such as <c>A</c> of <c>Tree&lt;A&gt;</c>.</summary>
    public IReadOnlyList<string> Parameters { get; }

    /// <summary>The cases of a sum, the one of a record, and none of a choice.</summary>
    public IReadOnlyList<TypeCase> Cases => _cases.Value;

    /// <summary>The types that a choice is between, without repeats or choices within them. Empty for the others.</summary>
    public IReadOnlyList<TypeExpr> Members => _members.Value;

    public TypeCase? Case(string name) => Cases.FirstOrDefault(c => c.Name == name);

    public static TypeDef Sum(string module, string name, IReadOnlyList<string> parameters, Func<IReadOnlyList<TypeCase>> cases) =>
        new(TypeDefKind.Sum, module, name, parameters, cases, static () => []);

    public static TypeDef Record(string module, string name, Func<IReadOnlyList<TypeField>> fields) =>
        new(TypeDefKind.Record, module, name, [], () => [new TypeCase(name, fields())], static () => []);

    public static TypeDef Choice(string module, string name, Func<IReadOnlyList<TypeExpr>> members) =>
        new(TypeDefKind.Choice, module, name, [], static () => [], () => Flat(members()));

    private static IReadOnlyList<TypeExpr> Flat(IEnumerable<TypeExpr> members) =>
        [.. members.SelectMany(m => m is UnionType union ? Flat(union.Choices) : [m]).Distinct()];

    /// <summary>A type that is written as this one is, and leads back to it, or generic where it has parameters.</summary>
    public TypeExpr Reference()
    {
        var plain = new NamedType(Name).Declaring(new(this, []));
        return Parameters.Count == 0 ? plain : new GenericType(Name, Parameters, plain);
    }

    /// <summary>The type of one case, which leads to this sum and to the case.</summary>
    public TypeExpr Reference(string caseName) => new NamedType(caseName).Declaring(new(this, [], caseName));

    public override string ToString() => _written ??= Written();

    private string Written()
    {
        var head = $"{Kind.ToString().ToLowerInvariant()} {(Module.Length > 0 ? $"{Module}/" : "")}{Name}";
        if (Parameters.Count > 0) head += $" [{string.Join(' ', Parameters)}]";
        var body = Kind == TypeDefKind.Choice
            ? Members.Select(m => m.ToString())
            : Cases.Select(c => $"({string.Join(' ', c.Fields.Select(f => $"({f.Name} {f.Type})").Prepend(c.Name))})"
                                + (c.As is null ? "" : $" :as {c.As}"));
        return $"({string.Join(' ', body.Prepend(head))})";
    }

    /// <summary>Whether both declare the same, wherever each was read from.</summary>
    public bool Equals(TypeDef? other) =>
        ReferenceEquals(this, other) || other is not null && Kind == other.Kind && Module == other.Module
        && Name == other.Name && Parameters.SequenceEqual(other.Parameters) && Members.SequenceEqual(other.Members)
        && Cases.Count == other.Cases.Count && Cases.Zip(other.Cases).All(p => p.First.Name == p.Second.Name
            && p.First.Fields.SequenceEqual(p.Second.Fields) && Equals(p.First.As, p.Second.As));

    public override bool Equals(object? obj) => Equals(obj as TypeDef);

    public override int GetHashCode() => HashCode.Combine(Kind, Module, Name);
}

/// <summary>What a type leads to where it is declared.</summary>
/// <param name="Definition">The declaration.</param>
/// <param name="Arguments">What the parameters are applied to; none where none are written.</param>
/// <param name="CaseName">The case that the type is of, where it is of one case of a sum.</param>
internal sealed record TypeDefUse(TypeDef Definition, IReadOnlyList<TypeExpr> Arguments, string? CaseName = null)
{
    public TypeCase? Case => CaseName is null ? null : Definition.Case(CaseName);
}

internal static class TypeDefs
{
    /// <summary>
    /// The declaration that a type is of, with its arguments, or null if it is of none. An <c>or</c> is a choice, by the
    /// name that <c>deftype</c> gave it where it has one.
    /// </summary>
    public static TypeDefUse? Of(TypeExpr type) => (type is GenericType open ? open.Body : type).Declared
        ?? (type is UnionType union
            ? new(TypeDef.Choice("", union.ToString(), () => union.Choices), [])
            : null);

    /// <summary>
    /// The cases of a <c>defunion</c> as written, which the fields' types are read from. <paramref name="named"/> says what
    /// a name means where it is written; a type that cannot be read is <see cref="TypeExpr.Any"/>.
    /// </summary>
    public static IReadOnlyList<TypeCase> Cases(IEnumerable<SExprBase> written, IReadOnlyList<string> parameters,
        Func<Symbol, TypeExpr> named, Func<string, Constraint?>? constraints = null) =>
    [
        .. written.OfType<List>()
            .Where(c => c is { IsEmpty: false, First: Symbol })
            .Select(c =>
            {
                var (fields, instance) = SplitCase(c);
                return new TypeCase(((Symbol)c.First).Name, Fields(fields, parameters, named, constraints),
                    instance is null ? null : Read(instance, parameters, named, constraints));
            })
    ];

    /// <summary>The fields of a case as written, and what follows its <c>:as</c>, or null where it has none.</summary>
    public static (IReadOnlyList<SExprBase> Fields, SExprBase? As) SplitCase(List written)
    {
        var parts = written.Rest.Where(f => !MetaClause.Is(f)).ToArray();
        return parts is [.., KeywordValue { Name: "as" }, var instance] ? (parts[..^2], instance) : (parts, null);
    }

    /// <summary>The fields of a case or a record as written, each a name or <c>(name :type T)</c>.</summary>
    public static IReadOnlyList<TypeField> Fields(IEnumerable<SExprBase> written, IReadOnlyList<string> parameters,
        Func<Symbol, TypeExpr> named, Func<string, Constraint?>? constraints = null)
    {
        var fields = new System.Collections.Generic.List<TypeField>();
        foreach (var each in written)
        {
            var bare = MetaClause.Strip(each).Bare;
            var (name, type) = TypeSyntax.IsAnnotated(bare) ? TypeSyntax.Split((List)bare) : (bare, null);
            if (name is Symbol symbol)
                fields.Add(new(symbol.Name, type is null ? TypeExpr.Any : Read(type, parameters, named, constraints)));
        }

        return fields;
    }

    /// <summary>A type as a declaration writes it, which is how both sources of a <see cref="TypeDef"/> read it.</summary>
    public static TypeExpr Read(SExprBase written, IReadOnlyList<string> parameters, Func<Symbol, TypeExpr> named,
        Func<string, Constraint?>? constraints = null)
    {
        TypeExpr Meaning(Symbol symbol)
        {
            if (parameters.Contains(symbol.Name)) return new TypeVariable(symbol.Name);
            var spelled = TypeSyntax.Canonical(symbol.Name);
            if (BuiltInType.All.ContainsKey(spelled)) return new NamedType(spelled);
            var meant = named(symbol);
            var use = (meant is GenericType open ? open.Body : meant).Declared;
            // Written by the declaration's own name, however it was reached.
            return use is null ? meant
                : use.CaseName is { } of ? use.Definition.Reference(of)
                : use.Definition.Reference();
        }

        try
        {
            return TypeSyntax.Read(written, Meaning, constraints, _ => { });
        }
        catch (EvalException)
        {
            // The form's own check says what is wrong with it.
            return TypeExpr.Any;
        }
    }
}
