namespace Lispish;

/// <summary>A type as .NET sees it, and the facts that only Lispish knows.</summary>
internal sealed record CarriedType(System.Type Carrier, bool AllowsNil, TypeExpr Facts);

// The one rule of what converts to what, asked by checks before running and at run time alike. A value of a .NET type is
// held to what a .NET call would take.
internal static class TypeRules
{
    internal static readonly HashSet<string> Sequences = ["List", "Vector", "Set", "Map", "LazySeq", "Array", "Seq"];

    public static CarriedType Carry(TypeExpr type)
    {
        var allowsNil = Admit.Accepts(NilValue.Instance, type);
        var carrier = type switch
        {
            NamedType named => Find(named.Name) ?? typeof(object),
            BoundedType bounded => Carry(bounded.Type).Carrier,
            WhereType where => Carry(where.Type).Carrier,
            ValuesType values => values.Values.Select(v => CarrierOf(v.Value)).Distinct().ToList() is [var one] ? one : typeof(object),
            ShapeType => typeof(MapValue),
            IntersectionType all => Carrying(all),
            FunctionType => typeof(object),
            UnionType union => union.Choices.Where(c => !c.Equals(TypeExpr.Nil)).ToList() is [var one] ? Carry(one).Carrier : typeof(object),
            _ => typeof(object)
        };
        if (type is UnionType && carrier == typeof(void)) carrier = typeof(object);
        else if (type is UnionType && allowsNil && carrier.IsValueType && Nullable.GetUnderlyingType(carrier) is null)
            carrier = typeof(Nullable<>).MakeGenericType(carrier);
        return new CarriedType(carrier, allowsNil, type);
    }

    // The class, where one is asked for, else the first interface.
    private static System.Type Carrying(IntersectionType all)
    {
        var carriers = all.All.Select(t => Carry(t).Carrier).Where(c => c != typeof(object)).ToList();
        return carriers.FirstOrDefault(c => !c.IsInterface) ?? carriers.FirstOrDefault() ?? typeof(object);
    }

    // The .NET type that a constraint such as System.IComparable<A> names, generic where it takes arguments.
    public static bool TryFindConstraint(string constraint, out System.Type found)
    {
        var bare = constraint.Split('<')[0];
        var arity = constraint.Contains('<') ? constraint.Count(c => c == ',') + 1 : 0;
        return DotNet.TryFindType(arity == 0 ? bare : $"{bare}<{new string(',', arity - 1)}>", out found);
    }

    // Whether values of a .NET type are of what a constraint names; so where nothing has the name.
    public static bool Meets(System.Type held, string constraint) =>
        !TryFindConstraint(constraint, out var wanted)
        || (wanted.IsGenericTypeDefinition ? Is(held, wanted) : wanted.IsAssignableFrom(held));

    internal static System.Type CarrierOf(SExprBase value) => DotNet.Natural(value)?.GetType() ?? value.GetType();

    internal static System.Type? Find(string name) =>
        BuiltInType.All.GetValueOrDefault(name)?.Carrier ?? (DotNet.TryFindType(name, out var type) ? type : null);

    // Whether a type is, derives from or implements a generic definition.
    internal static bool Is(System.Type type, System.Type definition) =>
        type.GetInterfaces().Prepend(type).Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition)
        || type.BaseType is { } parent && Is(parent, definition);

    internal static bool IsWalkedOnce(SExprBase value) =>
        value is LazySeq || value is DotNetObject { Value: System.Collections.IEnumerable held } && !IsCollection(held);

    // A HashSet is a collection only by its generic interfaces.
    internal static bool IsCollection(object value) => value is System.Collections.ICollection
        || value.GetType().GetInterfaces().Any(i => i.IsGenericType
            && (i.GetGenericTypeDefinition() == typeof(ICollection<>) || i.GetGenericTypeDefinition() == typeof(IReadOnlyCollection<>)));

    // The items of what can be walked without making or using up anything, which a lazy sequence cannot.
    internal static IEnumerable<SExprBase>? Items(SExprBase value) => value switch
    {
        DotNetObject { Value: System.Collections.IEnumerable held and not System.Collections.IDictionary } when IsCollection(held) =>
            held.Cast<object?>().Select(DotNet.ToLispish),
        List list => list,
        VectorValue vector => vector.Items,
        SetValue set => set.Items,
        ConsSequence or VectorTail when Remembered.IsMade((ISequence)value) => Lispish.Sequences.Items(value),
        _ => null
    };

    // A sequence that is made as it is walked has no length until it has been.
    internal static int? LengthOf(SExprBase value) => IsWalkedOnce(value) ? null : value switch
    {
        StringValue text => text.Value.Length,
        MapValue map => map.Count,
        DotNetObject { Value: System.Collections.ICollection held } => held.Count,
        _ => Items(value)?.Count() ?? 0
    };
}
