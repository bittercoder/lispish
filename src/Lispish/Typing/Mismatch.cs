namespace Lispish;

// One step from a value to one that it holds: an item by its place, or what a key of a map has, or the key itself.
internal readonly record struct PathStep(int Index, SExprBase? Key = null, bool IsKey = false)
{
    // The field of a record that the step is into.
    public string? Field { get; init; }

    public override string ToString() => Field is not null ? $"field {Field}"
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

    private Mismatch Within(PathStep step) => this with { Path = [step, .. Path] };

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
        NamedType named => named.Arguments.Any(HasShape),
        TupleType tuple => tuple.Items.Any(HasShape),
        UnionType union => union.Choices.Any(HasShape),
        BoundedType bounded => HasShape(bounded.Type),
        WhereType where => HasShape(where.Type),
        IntersectionType all => all.All.Any(HasShape),
        _ => false
    };

    /// <summary>The first thing in <paramref name="value"/> that the type refuses, or null.</summary>
    public static Mismatch? Find(SExprBase value, TypeExpr type, bool written, Func<SExprBase, SExprBase, bool>? passes = null) =>
        All(value, type, written, passes).FirstOrDefault();

    /// <summary>As <see cref="Find"/>, but everything that the type refuses.</summary>
    public static IEnumerable<Mismatch> All(SExprBase value, TypeExpr type, bool written,
        Func<SExprBase, SExprBase, bool>? passes = null)
    {
        if (written && value is Symbol or List) yield break;
        var inner = false;
        foreach (var found in Inner(value, type, written, passes))
        {
            inner = true;
            yield return found;
        }

        // What holds code is not yet the value that it will be.
        if (inner || written && !IsData(value)) yield break;
        if (!TypeRules.Accepts(value, type, passes)) yield return new(Trouble.Wrong, [], value, type);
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

    private static IEnumerable<Mismatch> Inner(SExprBase value, TypeExpr type, bool written,
        Func<SExprBase, SExprBase, bool>? passes)
    {
        IEnumerable<Mismatch> Of(SExprBase held, TypeExpr of) => All(held, of, written, passes);

        IEnumerable<Mismatch> Items(IEnumerable<SExprBase> items, Func<int, TypeExpr> of) =>
            items.SelectMany((held, i) => Of(held, of(i)).Select(m => m.Within(new(i))));

        var held = Held(type);
        // A value of another union is wrong as a whole.
        if (value is RecordValue { Type.Sum: { } sum } node
            && TypeArguments.Applied(held) is (var definition, { Count: > 0 } typeArguments)
            && (definition is null || sum.Equals(definition)))
        {
            foreach (var deep in TypeArguments.Find(node, typeArguments, passes))
                foreach (var wrong in Of(deep.Value, deep.Type))
                    yield return wrong with { Path = [.. deep.Path, .. wrong.Path] };
            yield break;
        }

        switch (value, held)
        {
            case (FrameValue frame, NamedType { Name: "Frame", Arguments: [var applied] }) when FrameSchema.Columns(applied) is { } columns:
                if (FrameSchema.Find(frame, columns, held, passes) is { } column) yield return column;
                break;
            case (MapValue map, ShapeType shape):
                // A key that is worked out may be any of them.
                var computed = written && map.Items.Keys.Any(k => k is Symbol or List);
                if (written && FindUnknownKey(value, held) is { Path.Count: 0 } unknown) yield return unknown;
                if (!computed)
                    foreach (var entry in shape.Entries)
                        if (!entry.Optional && !map.Items.ContainsKey(new KeywordValue(entry.Key)))
                            yield return new(Trouble.MissingKey, [], value, type) { Key = new KeywordValue(entry.Key) };
                foreach (var entry in shape.Entries)
                    if (map.Items.TryGetValue(new KeywordValue(entry.Key), out var has))
                        foreach (var wrong in Of(has, entry.Type))
                            yield return wrong.Within(new(0, new KeywordValue(entry.Key)));
                break;
            case (MapValue map, NamedType { Name: "Map", Arguments: [var key, var of] }):
                foreach (var entry in map.Items.OrderBy(e => (e.Key.Position.Line, e.Key.Position.Column))
                             .ThenBy(e => e.Key.ToSyntax(), StringComparer.Ordinal))
                {
                    foreach (var wrong in Of(entry.Key, key)) yield return wrong.Within(new(0, entry.Key, IsKey: true));
                    foreach (var wrong in Of(entry.Value, of)) yield return wrong.Within(new(0, entry.Key));
                }

                break;
            case (List or VectorValue or DotNetObject, TupleType tuple) when TypeRules.Items(value) is { } items:
                var all = items.ToList();
                if (all.Count != tuple.Items.Count) yield return new(Trouble.Count, [], value, tuple);
                else
                    foreach (var wrong in Items(all, i => tuple.Items[i]))
                        yield return wrong;
                break;
            // A set has no places to name, so only sequences are walked.
            case (_, NamedType { Arguments: [var each] } named)
                when value is not SetValue && IsKind(value, named.Name) && TypeRules.Items(value) is { } walked:
                foreach (var wrong in Items(walked, _ => each)) yield return wrong;
                break;
        }
    }

    private static bool IsKind(SExprBase value, string name) => value switch
    {
        List => name is "List" or "Seq",
        VectorValue => name is "Vector" or "Seq",
        DotNetObject => name is "Array" or "Seq",
        _ => name is "Seq"
    };

    internal static bool IsData(SExprBase code) => code switch
    {
        MapValue map => map.Items.All(e => IsData(e.Key) && IsData(e.Value)),
        VectorValue vector => vector.Items.All(IsData),
        SetValue set => set.Items.All(IsData),
        _ => TypeSyntax.IsLiteral(code)
    };
}
