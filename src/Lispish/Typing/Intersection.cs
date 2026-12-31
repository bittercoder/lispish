namespace Lispish;

// What (and A B) stands for. Shapes are one shape with the keys of both, so that all that knows shapes knows it.
internal static class Intersection
{
    public static TypeExpr Of(List written, TypeExpr[] types)
    {
        TypeExpr[] all = [.. types.SelectMany(t => t is IntersectionType within ? within.All : [t])];
        for (var i = 0; i < all.Length; i++)
        for (var j = i + 1; j < all.Length; j++)
            if (Disjoint(all[i], all[j]))
                throw Impossible(written, all[i], all[j]);

        if (all.All(t => t is ShapeType)) return Merged(written, [.. all.Cast<ShapeType>()]);
        return new IntersectionType(all);
    }

    // Whether no value is of both. Nothing is said of a name that only running knows.
    private static bool Disjoint(TypeExpr a, TypeExpr b) => (a, b) switch
    {
        (NamedType, NamedType) or (NamedType, ShapeType) or (ShapeType, NamedType) =>
            TypeRules.Between(a, b) == Fit.Never && TypeRules.Between(b, a) == Fit.Never,
        (DeclaredType { Record: { } x }, DeclaredType { Record: { } y }) => x != y,
        (RecordStaticType x, RecordStaticType y) => x.Name != y.Name,
        _ => false
    };

    private static TypeExpr Merged(List written, ShapeType[] shapes)
    {
        var entries = shapes.SelectMany(s => s.Entries).GroupBy(e => e.Key, StringComparer.Ordinal).Select(same =>
        {
            var types = same.Select(e => e.Type).Distinct().ToArray();
            return new ShapeEntry(same.Key, types.Length == 1 ? types[0] : Of(written, types), same.All(e => e.Optional));
        });
        return new ShapeType([.. entries]) { Open = shapes.Any(s => s.Open) }.Computed(written.ToSyntax());
    }

    private static EvalException Impossible(List written, TypeExpr a, TypeExpr b) => TypeSyntax.Bad(
        $"nothing can be {written.ToSyntax()}, as no value is both {a} and {b}", written.Position,
        $"no value is both {a} and {b}", $"For a value that may be either, write (or {a} {b}).");
}
