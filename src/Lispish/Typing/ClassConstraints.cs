namespace Lispish;

// :exact and :derived, which take only a class itself, or only what derives from it.
internal static class ClassConstraints
{
    public const string Exact = "exact";
    public const string Derived = "derived";

    public static bool IsOne(string name) => name is Exact or Derived;

    // The mode that a type's bounds give, or null for a plain one.
    public static string? ModeOf(TypeExpr type) =>
        type is BoundedType bounded ? bounded.Bounds.FirstOrDefault(b => IsOne(b.Name))?.Name : null;

    // A built-in type of Lispish's own is no class, apart from Object.
    public static bool CanFollow(string head) => head == "Object" || !BuiltInType.All.ContainsKey(head);

    // The type that a deftype's bounds or test are put on.
    public static TypeExpr Beneath(TypeExpr type) => type switch
    {
        BoundedType bounded => Beneath(bounded.Type),
        WhereType where => Beneath(where.Type),
        _ => type
    };

    // Held to the type that the bound is put on, which is looked up when a value is first asked where it is not yet there.
    public static Constraint On(Constraint constraint, TypeExpr type)
    {
        var name = (type as NamedType)?.Name ?? (type as DeclaredType)?.Name;
        var found = name is null ? null : TypeRules.Find(name);
        var exact = constraint.Name == Exact;
        return constraint with
        {
            Native = (value, _) => (found ??= name is null ? null : TypeRules.Find(name)) is not { } wanted
                                   || (exact ? IsItself(value, wanted) : IsBelow(value, wanted))
        };
    }

    private static bool IsItself(SExprBase value, Type wanted) =>
        value is DotNetObject { Value: { } held } && Open(held.GetType(), wanted) == wanted;

    // Any value of Lispish's own is derived from Object.
    private static bool IsBelow(SExprBase value, Type wanted) =>
        value is DotNetObject { Value: { } held }
            ? Derives(held.GetType(), wanted)
            : wanted == typeof(object) && value is not NilValue;

    private static Type Open(Type held, Type wanted) =>
        wanted.IsGenericTypeDefinition && held.IsGenericType ? held.GetGenericTypeDefinition() : held;

    // Whether one type derives from another at any number of steps, and is not that type.
    public static bool Derives(Type type, Type from)
    {
        for (var at = type.BaseType; at is not null; at = at.BaseType)
            if (Open(at, from) == from)
                return true;
        return from.IsInterface && Open(type, from) != from
            && (from.IsAssignableFrom(type) || type.GetInterfaces().Any(i => Open(i, from) == from));
    }

    // What is wrong with putting the bound on the type, or null. A name that says nothing yet is let be.
    public static (string Message, string Label, string Hint)? Fault(string bound, TypeExpr type, string written)
    {
        var exact = bound == Exact;
        var option = $":{bound}";
        if (type is DeclaredType { IsRecord: true }) return Sealed(written, "a record");
        if (type is DeclaredProtocol) return Interface(written, "a protocol");
        if (type.Declared?.Definition.Kind is TypeDefKind.Sum or TypeDefKind.Choice)
            return ($"{option} is for a class, and {written} is a union", "a union is not a class",
                $"Write the case that you mean, or {written} for any of its cases.");
        if (type is not NamedType named || TypeRules.Find(named.Name) is not { } found) return null;
        if (found.IsInterface) return Interface(written, "an interface");
        if (found.IsSealed) return Sealed(written, "sealed");
        return found.IsAbstract
            ? exact
                ? ($"no value is exactly a {written}, which is abstract", "no object is exactly an abstract class",
                    $"Write {written} to take the classes that derive from it.")
                : ($":derived says nothing of {written}, which is abstract", "every value of an abstract class is derived from it",
                    $"Write {written} by itself.")
            : null;

        (string, string, string) Sealed(string name, string what) => exact
            ? ($":exact says nothing of {name}, which is {what}", "nothing derives from it, so every value is exact", $"Write {name} by itself.")
            : ($"nothing derives from {name}, which is {what}", "nothing derives from it, so no value fits",
                $"Write {name} by itself to take its values.");

        (string, string, string) Interface(string name, string what) => exact
            ? ($"no value is exactly a {name}, which is {what}", "no object is exactly an interface or protocol",
                $"Write {name} to take what has it.")
            : ($":derived says nothing of {name}, which is {what}", "what has it is never it exactly", $"Write {name} by itself.");
    }

    // How a type with one of these bounds, or one given where one is wanted, relates by the class of each side. Null
    // where that cannot be told, which leaves the question to the other rules.
    public static Answer? Relate(TypeExpr given, TypeExpr wanted)
    {
        var (have, want) = (ModeOf(given), ModeOf(wanted));
        if (have is null && want is null) return null;
        if (ClassIn(given) is not { } a || ClassIn(wanted) is not { } b) return null;
        switch (have, want)
        {
            case (Exact, null):
                // Where neither class derives from the other, there may be a conversion, which the other rules know.
                return b.IsAssignableFrom(a) ? Answer.Yes : a.IsAssignableFrom(b) ? Answer.No : null;
            case (Exact, _):
                return (want == Exact ? a == b : Derives(a, b)) ? Answer.Yes : Answer.No;
            case (Derived, null):
                return b.IsAssignableFrom(a) ? Answer.Yes : null;
            case (Derived, Derived):
                return b.IsAssignableFrom(a) ? Answer.Yes : Overlap(a.IsAssignableFrom(b));
            case (Derived, Exact):
                return Overlap(Derives(b, a));
            case (_, Derived):
                return Derives(a, b) ? Answer.Yes : Overlap(a.IsAssignableFrom(b) || b.IsAssignableFrom(a));
            default:
                return Overlap(a.IsAssignableFrom(b));
        }

        // Two interfaces, or a class that may be derived from with an interface, may meet in a class not yet made.
        Answer Overlap(bool may) =>
            may || (a.IsInterface && !b.IsSealed) || (b.IsInterface && !a.IsSealed) ? Answer.Maybe : Answer.No;
    }

    // A value that new has just made, which is of the class itself.
    public static TypeExpr Made(TypeExpr type) => new BoundedType(type, new Bound(Exact));

    // What is left of a type where a test for one of these failed: the exact class leaves what derives from it, and
    // what derives from it leaves the class. Null where the test says nothing of the type.
    public static TypeExpr? LeftBy(TypeExpr type, TypeExpr tested)
    {
        if (tested is not BoundedType { Bounds: [var bound] } bounded || !IsOne(bound.Name)) return null;
        var other = bound.Name == Exact ? Derived : Exact;
        var left = (type is UnionType union ? union.Choices : [type])
            .Select(member => member.Equals(bounded.Type)
                ? new BoundedType(member, new Bound(other) { Constraint = On(Constraint.BuiltIn(other)!, member) })
                : member)
            .ToArray();
        return left.Contains(type) || type is UnionType before && left.SequenceEqual(before.Choices)
            ? null
            : TypeSubstitution.Union(left);
    }

    private static Type? ClassIn(TypeExpr type)
    {
        if (type is BoundedType bounded) type = bounded.Type;
        return type is NamedType { Arguments.Count: 0 } named && CanFollow(named.Name) ? TypeRules.Find(named.Name) : null;
    }
}
