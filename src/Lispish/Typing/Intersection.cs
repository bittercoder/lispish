namespace Lispish;

// What (and A B) stands for. Shapes are one shape with the keys of both, so that all that knows shapes knows it.
internal static class Intersection
{
    public static TypeExpr Of(List written, TypeExpr[] types)
    {
        var all = Flat(types);
        for (var i = 0; i < all.Length; i++)
        for (var j = i + 1; j < all.Length; j++)
            // Two shapes are merged, which says more of the key that differs.
            if ((all[i] is not ShapeType || all[j] is not ShapeType) && Relations.Disjoint(all[i], all[j]))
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

    private static TypeExpr Merged(List? written, ShapeType[] shapes)
    {
        var entries = shapes.SelectMany(s => s.Entries).GroupBy(e => e.Key, StringComparer.Ordinal).Select(same =>
        {
            var types = same.Select(e => e.Type).Distinct().ToArray();
            var optional = same.All(e => e.Optional);
            // A dictionary without the key is of both, however its two types differ.
            var type = types.Length == 1 ? types[0]
                : optional && types.Any(t => types.Any(o => Relations.Disjoint(t, o))) ? new NamedType("Nothing")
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
