namespace Lispish;

// What (and A B) stands for. Shapes are one shape with the keys of both, so that all that knows shapes knows it.
internal static class Intersection
{
    public static TypeExpr Of(List written, TypeExpr[] types)
    {
        var all = Flat(types);
        for (var i = 0; i < all.Length; i++)
        for (var j = i + 1; j < all.Length; j++)
            if (Disjoint(all[i], all[j]))
                throw Impossible(written, all[i], all[j]);

        return all.All(t => t is ShapeType) ? Merged(written, [.. all.Cast<ShapeType>()]) : new IntersectionType(all);
    }

    // For types made from others, where there is nothing written to blame: what no value can be then refuses them all.
    public static TypeExpr Again(TypeExpr[] types)
    {
        var all = Flat(types);
        if (!all.All(t => t is ShapeType)) return new IntersectionType(all);
        return Merged(null, [.. all.Cast<ShapeType>()]);
    }

    // The keys that the type says a dictionary of it has.
    public static ShapeType? ShapeIn(TypeExpr? type) => type switch
    {
        ShapeType shape => shape,
        IntersectionType all when all.All.OfType<ShapeType>().ToArray() is { Length: > 0 } shapes =>
            (ShapeType)Merged(null, shapes),
        _ => null
    };

    private static TypeExpr[] Flat(TypeExpr[] types) =>
        [.. types.SelectMany(t => t is IntersectionType within ? within.All : [t])];

    // Whether no value is of both. Nothing is said of a name that only running knows.
    private static bool Disjoint(TypeExpr a, TypeExpr b) => (a, b) switch
    {
        (BoundedType bounded, _) => Disjoint(bounded.Type, b),
        (WhereType where, _) => Disjoint(where.Type, b),
        (_, BoundedType or WhereType) => Disjoint(b, a),
        (UnionType union, _) => union.Choices.All(c => Disjoint(c, b)),
        (_, UnionType) => Disjoint(b, a),
        // The empty collection is of either.
        (NamedType x, NamedType y) when x.Name == y.Name => false,
        (DeclaredType { Record: { } x }, DeclaredType { Record: { } y }) => x != y,
        (ShapeType, DeclaredType { Record: { } }) or (DeclaredType { Record: { } }, ShapeType) => true,
        (NamedType named, ShapeType) => NoDictionary(named),
        (ShapeType, NamedType named) => NoDictionary(named),
        (NamedType named, DeclaredType { Record: { } }) => NoDictionary(named),
        (DeclaredType { Record: { } }, NamedType named) => NoDictionary(named),
        _ => Unify.Never(a, b) && Unify.Never(b, a)
    };

    // A built-in type that no dictionary or record is.
    private static bool NoDictionary(NamedType named) =>
        named.Name is not ("Any" or "Object" or "Seq" or "Map") && BuiltInType.All.ContainsKey(named.Name);

    private static TypeExpr Merged(List? written, ShapeType[] shapes)
    {
        var entries = shapes.SelectMany(s => s.Entries).GroupBy(e => e.Key, StringComparer.Ordinal).Select(same =>
        {
            var types = same.Select(e => e.Type).Distinct().ToArray();
            var optional = same.All(e => e.Optional);
            // A dictionary without the key is of both, however its two types differ.
            var type = types.Length == 1 ? types[0]
                : optional && types.Any(t => types.Any(o => Disjoint(t, o))) ? new NamedType("Nothing")
                : written is null ? Again(types)
                : Of(written, types);
            return new ShapeEntry(same.Key, type, optional);
        });
        var merged = new ShapeType([.. entries]) { Open = shapes.Any(s => s.Open) };
        return written is null ? merged : merged.Computed(written.ToSyntax());
    }

    private static EvalException Impossible(List written, TypeExpr a, TypeExpr b)
    {
        var error = TypeSyntax.Bad($"nothing can be {written.ToSyntax()}, as no value is both {a} and {b}", written.Position,
            $"no value is both {a} and {b}", $"For a value that may be either, write (or {a} {b}).");
        error.IsImpossibleType = true;
        return error;
    }
}
