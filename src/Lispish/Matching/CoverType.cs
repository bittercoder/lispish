namespace Lispish;

internal enum CoverKind { Sum, Record, Bool, List, Nil, Value, Type, Other }

/// <summary>The constructors that are told apart together, such as the cases of one sum, or true and false.</summary>
internal sealed class CoverFamily(string id, CoverKind kind, Func<CoverFamily, IReadOnlyList<CoverCtor>> ctors)
{
    private IReadOnlyList<CoverCtor>? _ctors;

    public string Id => id;

    public CoverKind Kind => kind;

    public IReadOnlyList<CoverCtor> Ctors => _ctors ??= ctors(this);

    public static readonly CoverFamily Bool = new("bool", CoverKind.Bool, f =>
    [
        new("bool:true", 0, f, "true") { Value = new BooleanValue(true), Type = new NamedType("Boolean") },
        new("bool:false", 0, f, "false") { Value = new BooleanValue(false), Type = new NamedType("Boolean") }
    ]);

    public static readonly CoverFamily List = ListOf(CoverType.Unknown);

    // A tuple is a list of one length, so it is made in one way only.
    public static CoverFamily TupleOf(IReadOnlyList<TypeExpr> items) => new("list", CoverKind.List, family => items.Count == 0
        ? [new("list:empty", 0, family, "empty")]
        :
        [
            new("list:cons", 2, family, "cons")
            {
                Field = at => at == 0 ? CoverType.Of(items[0]) : CoverType.Of(() => TupleOf([.. items.Skip(1)]).Ctors)
            }
        ]);

    public static CoverFamily ListOf(CoverType item) => new("list", CoverKind.List, family =>
    [
        new("list:empty", 0, family, "empty"),
        new("list:cons", 2, family, "cons") { Field = at => at == 0 ? item : CoverType.Of(() => ListOf(item).Ctors) }
    ]);

    /// <summary>The cases of a sum, or the one of a record.</summary>
    /// <param name="definition">The declaration.</param>
    /// <param name="qualifier">What is written before a case's name, such as <c>results/</c>.</param>
    /// <param name="field">The type of a field's column, given the type the field is declared.</param>
    /// <param name="only">The one case that the value is known to be of, or null.</param>
    public static CoverFamily Of(TypeDef definition, string qualifier, Func<TypeExpr, CoverType> field, string? only = null,
        IReadOnlyList<TypeExpr>? arguments = null)
    {
        var id = $"{definition.Module}/{definition.Name}";
        var kind = definition.Kind == TypeDefKind.Record ? CoverKind.Record : CoverKind.Sum;
        return new(id, kind, family =>
        [
            .. definition.Cases.Where(c => (only is null || c.Name == only)
                && (arguments is null || SumTypes.CanBe(definition, c, arguments))).Select(c => new CoverCtor(
                $"{id}#{c.Name}", c.Fields.Count, family, c.Name)
            {
                Qualifier = qualifier,
                Fields = [.. c.Fields.Select(f => f.Name)],
                As = c.As,
                // A case that says what it makes says what the parameters are in its fields.
                Field = at => field(c.As is null || arguments is null
                    ? c.Fields[at].Type
                    : Solved(definition, c, arguments, c.Fields[at].Type))
            })
        ]);
    }

    private static TypeExpr Solved(TypeDef definition, TypeCase made, IReadOnlyList<TypeExpr> arguments, TypeExpr field)
    {
        var solved = SumTypes.Solve(definition, made, arguments);
        return TypeSubstitution.Of(field, v => solved?.GetValueOrDefault(v.Name) ?? TypeExpr.Any);
    }
}

/// <summary>One way that a value can be made.</summary>
internal sealed record CoverCtor(string Key, int Arity, CoverFamily? Family, string Name)
{
    public CoverKind Kind => Family?.Kind ?? Sort;

    // The kind of a constructor that is of no family.
    public CoverKind Sort { get; init; } = CoverKind.Other;

    public string Qualifier { get; init; } = "";

    public IReadOnlyList<string> Fields { get; init; } = [];

    // The instance of its sum that a case says it makes.
    public TypeExpr? As { get; init; }

    public Func<int, CoverType> Field { get; init; } = static _ => CoverType.Unknown;

    public SExprBase? Value { get; init; }

    // What a type pattern is asked of.
    public TypeExpr? Type { get; init; }

    public bool IsEnum { get; init; }

    public static readonly CoverCtor Nil = new("nil", 0, null, "nil") { Sort = CoverKind.Nil, Value = NilValue.Instance, Type = TypeExpr.Nil };

    public static CoverCtor Constant(SExprBase value, bool isEnum = false) => value switch
    {
        NilValue => Nil,
        BooleanValue b => CoverFamily.Bool.Ctors[b.Value ? 0 : 1],
        _ => new CoverCtor($"value:{value.ToSyntax()}", 0, null, value.ToSyntax())
        {
            Sort = CoverKind.Value, Value = value, IsEnum = isEnum,
            // A member of an enum is of the enum, which the keyword that writes it does not say.
            Type = isEnum ? null
                : value is KeywordValue ? new NamedType("Keyword")
                : Inference.LiteralName(value) is { } name ? new NamedType(name) : null
        }
    };
}

/// <summary>What is known of the values that a column of patterns is matched against.</summary>
internal sealed class CoverType
{
    private readonly Lazy<IReadOnlyList<CoverCtor>?> _ctors;

    private CoverType(Func<IReadOnlyList<CoverCtor>?> ctors) => _ctors = new(ctors);

    /// <summary>The constructors that a value can have, or null where they cannot be listed.</summary>
    public IReadOnlyList<CoverCtor>? Ctors => _ctors.Value;

    public static readonly CoverType Unknown = new(static () => null);

    public static CoverType Of(Func<IReadOnlyList<CoverCtor>?> ctors) => new(ctors);

    public static CoverType Of(TypeExpr? type) => type is null ? Unknown : new(() => CtorsOf(type));

    /// <summary>A type whose values cannot be listed, as one way of making a value that only a pattern for all of it fits.</summary>
    public static CoverType Whole(TypeExpr type) => new(() => [OfType(type)]);

    private static CoverCtor OfType(TypeExpr type) =>
        new($"type:{type}", 1, null, type.ToString()) { Sort = CoverKind.Type, Type = type };

    private static IReadOnlyList<CoverCtor>? CtorsOf(TypeExpr type)
    {
        if (type.Equals(TypeExpr.Nil)) return [CoverCtor.Nil];
        if (type is UnionType union) return Between(union.Choices);
        if (TypeDefs.Of(type) is { } use)
        {
            if (use.Definition.Kind == TypeDefKind.Choice) return Between(use.Definition.Members);
            return CoverFamily.Of(use.Definition, "",
                field => Of(SumTypes.Filled(field, use.Definition, use.Arguments)), use.CaseName, use.Arguments).Ctors;
        }

        return type switch
        {
            ValuesType { Open: false } set => [.. set.Values.Select(v => CoverCtor.Constant(v.Value, set.IsEnum))],
            NamedType { Name: "Boolean" } => CoverFamily.Bool.Ctors,
            NamedType { Name: "List" or "Vector" } list =>
                CoverFamily.ListOf(Of(list.Arguments is [var item] ? item : TypeExpr.Any)).Ctors,
            TupleType tuple => CoverFamily.TupleOf(tuple.Items).Ctors,
            NamedType named when !BuiltInType.All.ContainsKey(named.Name) && DotNet.TryFindType(named.Name, out var found)
                && found.IsEnum => Members(found),
            _ => null
        };
    }

    // A .NET enum can hold a number that no member has, so only a wildcard covers it. One of defenum's cannot.
    private static IReadOnlyList<CoverCtor> Members(Type found)
    {
        var values = DotNet.EnumValues(found).Select(v => CoverCtor.Constant(v.Value, isEnum: true));
        return DotNet.IsDefinedEnum(found)
            ? [.. values]
            : [.. values, new CoverCtor("other", 0, null, "a number with no name") { Sort = CoverKind.Other }];
    }

    // The constructors of a choice: those of each member, or the member itself where they cannot be listed.
    private static IReadOnlyList<CoverCtor>? Between(IReadOnlyList<TypeExpr> members)
    {
        var found = new Dictionary<string, CoverCtor>(StringComparer.Ordinal);
        foreach (var member in members)
        {
            // A union that a program declares is equal to Any, and has cases to list.
            if (member.Equals(TypeExpr.Any) && member.Declared is null) return null;
            foreach (var ctor in CtorsOf(member) ?? [OfType(member)])
            {
                // Two instances of one sum have the same cases, whose fields may hold different things.
                if (!found.TryAdd(ctor.Key, ctor) && ctor.Arity > 0 && ctor.Family is { Kind: CoverKind.Sum or CoverKind.Record })
                    found[ctor.Key] = found[ctor.Key] with { Field = static _ => CoverType.Unknown };
            }
        }

        return [.. found.Values];
    }
}
