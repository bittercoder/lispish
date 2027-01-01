namespace Lispish;

// A type that takes type arguments, such as one that deftype or defunion names with variables.
internal sealed class GenericType(string name, IReadOnlyList<string> variables, TypeExpr body) : TypeExpr
{
    public IReadOnlyList<string> Variables => variables;

    public TypeExpr Body => body;

    private protected override string Spelled() => name;

    // A generic union is the union; a generic name of any other type is its variables and what it stands for.
    private protected override (string, IReadOnlyList<TypeExpr>)? Atom => body.Declared is null ? null : (name, []);

    private protected override TypeDefUse? Declaration => body.Declared;

    private protected override bool SameParts(TypeExpr other) => other is GenericType generic
        && generic.Body.Declared is null && Variables.SequenceEqual(generic.Variables) && body.Equals(generic.Body);

    private protected override int Hash() => body.Declared is null ? body.GetHashCode() : base.Hash();

    // The type with each variable replaced, shown as it was applied.
    public TypeExpr Apply(IReadOnlyList<TypeExpr> arguments)
    {
        var bound = variables.Select((v, i) => (v, Type: i < arguments.Count ? arguments[i] : Any))
            .ToDictionary(p => p.v, p => p.Type, StringComparer.Ordinal);
        var applied = TypeSubstitution.Of(body, v => bound.GetValueOrDefault(v.Name));
        // A match-type that has its answer is shown as that, and keeps how it was asked.
        if (body is MatchType && applied is not MatchType && arguments.Count > 0)
        {
            var asked = Applied(name, arguments);
            var chosen = applied.Spelling.Because is { } why ? applied.Chosen($"{asked} is {applied}, as {why}") : applied;
            return chosen.Computed(asked);
        }

        var made = applied is DeclaredType { IsOnlyWritten: false } declared
            ? declared.WithArguments(arguments)
            : arguments.Count == 0 ? applied.Named(name) : applied.Named(Applied(name, arguments));
        return applied.Declared is { } use ? made.Declaring(use with { Arguments = arguments }) : made;
    }
}

// A type with its variables replaced; a variable that nothing is given for stays.
internal static class TypeSubstitution
{
    public static TypeExpr Of(TypeExpr type, Func<TypeVariable, TypeExpr?> bound)
    {
        TypeExpr Each(TypeExpr t) => Of(t, bound);
        return type switch
        {
            { Declared: { Arguments.Count: > 0 } use } => Reapplied(type, use, [.. use.Arguments.Select(Each)]),
            TypeVariable v => bound(v) ?? v,
            MatchType m => m.Substitute(bound),
            NamedType { Arguments.Count: > 0 } n => new NamedType(n.Name, [.. n.Arguments.Select(Each)]),
            UnionType u => Union([.. u.Choices.Select(Each)]),
            IntersectionType all => Intersection.Again([.. all.All.Select(Each)]),
            TupleType t => new TupleType([.. t.Items.Select(Each)]),
            ShapeType s => new ShapeType([.. s.Entries.Select(e => e with { Type = Each(e.Type) })]) { Open = s.Open },
            BoundedType b => new BoundedType(Each(b.Type), [.. b.Bounds]),
            WhereType w => new WhereType(Each(w.Type), w.Test, w.Description),
            FunctionType f => new FunctionType([.. f.Parameters.Select(Each)], Each(f.Result),
                f.Rest is null ? null : Each(f.Rest), f.Keys is null ? null : (ShapeType)Each(f.Keys)),
            _ => type
        };
    }

    // A generic union or a case of one, with what it is applied to replaced, in the declaration and in how it is written.
    private static TypeExpr Reapplied(TypeExpr type, TypeDefUse use, TypeExpr[] arguments) =>
        arguments.Zip(use.Arguments).All(p => ReferenceEquals(p.First, p.Second))
            ? type
            : SumTypes.Applied(type, use with { Arguments = arguments });

    // T for (or T nil), and any other type as it is.
    public static TypeExpr WithoutNil(TypeExpr type) =>
        type is UnionType union && union.Choices.Where(c => !c.Equals(TypeExpr.Nil)).ToArray() is [var one] ? one : type;

    // Without saying the same thing twice, and without nesting one union in another.
    public static TypeExpr Union(params TypeExpr[] choices)
    {
        var flat = choices.SelectMany(c => c is UnionType u ? u.Choices : [c]).Distinct().ToArray();
        return flat.Any(c => c.Equals(TypeExpr.Any)) ? TypeExpr.Any : flat is [var one] ? one : new UnionType(flat);
    }
}
