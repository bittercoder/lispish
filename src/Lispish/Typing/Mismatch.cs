namespace Lispish;

// One step from a value to one that it holds: an item by its place, or what a key of a map has, or the key itself.
internal readonly record struct PathStep(int Index, SExprBase? Key = null, bool IsKey = false)
{
    // The field of a record that the step is into.
    public string? Field { get; init; }

    // A step into what an atom or a tref holds.
    public bool IntoCell { get; init; }

    public override string ToString() => IntoCell ? "the value" : Field is not null ? $"field {Field}"
        : Key is null ? Index < 0 ? "an item" : $"item {Index + 1}"
        : IsKey ? $"the key {Key.ToSyntax()}"
        : Key is KeywordValue ? $"key {Key.ToSyntax()}" : $"the value at {Key.ToSyntax()}";
}

internal enum Trouble { Wrong, MissingKey, UnknownKey, Count, MissingColumn, ExtraColumn, ColumnType, MissingCell }

// What in a value does not fit its type, and where. A value is either one that was evaluated, or code as it is written,
// of which only the literals are judged and only there are the keys that a shape does not have refused.
internal sealed record Mismatch(Trouble Trouble, IReadOnlyList<PathStep> Path, SExprBase Value, TypeExpr Type)
{
    // The key that is missing or unknown.
    public SExprBase? Key { get; init; }

    internal Mismatch Within(PathStep step) => this with { Path = [step, .. Path] };

    /// <summary>Where the trouble is in what is written for the whole value, as far as that can be followed.</summary>
    public SourcePosition PositionIn(SExprBase written) => PositionIn(written, out _);

    /// <summary>As the other, and says whether the value itself was reached.</summary>
    public SourcePosition PositionIn(SExprBase written, out bool reached)
    {
        reached = true;
        var at = written;
        foreach (var step in Path)
        {
            var next = at switch
            {
                VectorValue vector when step.Key is null && step.Index < vector.Items.Count() => vector.Items.ElementAt(step.Index),
                List { First: Symbol { Name: "list" or "vector" } } call when step.Key is null && step.Index < call.Count - 1 =>
                    call[step.Index + 1],
                MapValue map when step.Key is not null && map.Items.TryGetKey(step.Key, out var key) =>
                    step.IsKey ? key : map.Items[key],
                _ => null
            };
            if (next is null)
            {
                reached = false;
                break;
            }

            at = next;
        }

        if (Trouble == Trouble.UnknownKey && at is MapValue holder && holder.Items.TryGetKey(Key!, out var unknown)) at = unknown;
        return at.Position.IsKnown ? at.Position : written.Position;
    }

    /// <summary>Whether a type has a shape in it, whose keys are checked in what is written.</summary>
    public static bool HasShape(TypeExpr type) => type switch
    {
        ShapeType => true,
        NamedType named => AnyHasShape(named.Arguments),
        TupleType tuple => AnyHasShape(tuple.Items),
        UnionType union => AnyHasShape(union.Choices),
        BoundedType bounded => HasShape(bounded.Type),
        WhereType where => HasShape(where.Type),
        IntersectionType all => AnyHasShape(all.All),
        _ => false
    };

    // Asked of every checked argument, so by index, which allocates nothing.
    private static bool AnyHasShape(IReadOnlyList<TypeExpr> types)
    {
        for (var i = 0; i < types.Count; i++)
            if (HasShape(types[i]))
                return true;
        return false;
    }

    /// <summary>The first key of a written map that its shape does not have, or null.</summary>
    public static Mismatch? FindUnknownKey(SExprBase value, TypeExpr type)
    {
        switch (value, Held(type))
        {
            case (MapValue map, ShapeType shape):
                foreach (var key in map.Items.Keys.Where(k => k is not (Symbol or List))
                             .OrderBy(k => (k.Position.Line, k.Position.Column)))
                    if (key is not KeywordValue keyword || shape.Entries.All(e => e.Key != keyword.Name))
                        return new(Trouble.UnknownKey, [], value, type) { Key = key };
                return Each(map, shape, FindUnknownKey);
            case (MapValue map, IntersectionType all):
                // A key is known where any of the types has it, so the shapes are judged as one.
                var shapes = all.All.Select(Held).OfType<ShapeType>().ToList();
                if (shapes.Count > 0)
                {
                    var entries = shapes.SelectMany(s => s.Entries).GroupBy(e => e.Key, (_, same) => same.Count() == 1
                        ? same.First()
                        : same.First() with { Type = new IntersectionType([.. same.Select(e => e.Type)]) });
                    return FindUnknownKey(map, new ShapeType([.. entries]) { Open = shapes.Any(s => s.Open) });
                }

                return all.All.Select(part => FindUnknownKey(map, part)).FirstOrDefault(m => m is not null);
            case (MapValue map, NamedType { Name: "Map", Arguments: [_, var of] }):
                return map.Items.Select(e => FindUnknownKey(e.Value, of)?.Within(new(0, e.Key))).FirstOrDefault(m => m is not null);
            case (VectorValue vector, TupleType tuple):
                return vector.Items.Zip(tuple.Items, FindUnknownKey).Select((m, i) => m?.Within(new(i))).FirstOrDefault(m => m is not null);
            case (VectorValue vector, NamedType { Arguments: [var item] }):
                return vector.Items.Select((held, i) => FindUnknownKey(held, item)?.Within(new(i))).FirstOrDefault(m => m is not null);
            default:
                return null;
        }
    }

    private static Mismatch? Each(MapValue map, ShapeType shape, Func<SExprBase, TypeExpr, Mismatch?> find) =>
        shape.Entries
            .Select(e => map.Items.TryGetValue(new KeywordValue(e.Key), out var held)
                ? find(held, e.Type)?.Within(new(0, new KeywordValue(e.Key)))
                : null)
            .FirstOrDefault(m => m is not null);

    // T for (or T nil), and what a bound or a test is put on.
    internal static TypeExpr Held(TypeExpr type) => type switch
    {
        UnionType { Choices: [var one, var other] } when other.Equals(TypeExpr.Nil) => Held(one),
        UnionType { Choices: [var nil, var one] } when nil.Equals(TypeExpr.Nil) => Held(one),
        BoundedType bounded => Held(bounded.Type),
        WhereType where => Held(where.Type),
        _ => type
    };

    internal static bool IsData(SExprBase code) => code switch
    {
        MapValue map => map.Items.All(e => IsData(e.Key) && IsData(e.Value)),
        VectorValue vector => vector.Items.All(IsData),
        SetValue set => set.Items.All(IsData),
        _ => TypeSyntax.IsLiteral(code)
    };
}
