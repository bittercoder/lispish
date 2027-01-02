namespace Lispish;

// What in a value, or in code, does not fit a type. What is inside is looked at first, and what holds it is refused as a
// whole only where nothing inside is.
internal static partial class Admit
{
    private static IEnumerable<Mismatch> Refusing(SExprBase value, TypeExpr type, IEnumerable<Mismatch> inside,
        Func<SExprBase, TypeExpr, bool> refuses)
    {
        var found = false;
        foreach (var wrong in inside)
        {
            found = true;
            yield return wrong;
        }

        if (!found && refuses(value, type)) yield return new(Trouble.Wrong, [], value, type);
    }

    /// <summary>The first thing in <paramref name="value"/> that the type refuses, or null.</summary>
    public static Mismatch? FirstRefusal(SExprBase value, TypeExpr type, bool written,
        Func<SExprBase, SExprBase, bool>? passes = null) =>
        Refusals(value, type, written, passes).FirstOrDefault();

    /// <summary>
    /// Everything that the type refuses. A value is either one that was evaluated, or code as it is written, of which
    /// only the literals are judged and only there are the keys that a shape does not have refused.
    /// </summary>
    public static IEnumerable<Mismatch> Refusals(SExprBase value, TypeExpr type, bool written,
        Func<SExprBase, SExprBase, bool>? passes = null) =>
        Refusing(value, type, written && value is Symbol or List ? [] : Held(value, type, written, passes),
            // What holds code is not yet the value that it will be.
            (held, of) => !(written && (held is Symbol or List || !Mismatch.IsData(held))) && !Accepts(held, of, passes));

    /// <summary>
    /// The items of a collection that is written out, or made by one of the language's functions, that
    /// <paramref name="refuses"/> says no value of their type can be.
    /// </summary>
    public static IEnumerable<Mismatch> WrittenRefusals(SExprBase code, TypeExpr wanted, Func<Symbol, bool> isLanguage,
        Func<SExprBase, TypeExpr, bool> refuses) =>
        WrittenParts(code, wanted, isLanguage).SelectMany(part =>
            Refusing(part.Value, part.Type, WrittenRefusals(part.Value, part.Type, isLanguage, refuses), refuses)
                .Select(wrong => wrong.Within(part.Step)));

    private static IEnumerable<Mismatch> Held(SExprBase value, TypeExpr type, bool written,
        Func<SExprBase, SExprBase, bool>? passes)
    {
        IEnumerable<Mismatch> Of(Part part) =>
            Refusals(part.Value, part.Type, written, passes).Select(wrong => wrong.Within(part.Step));

        var held = Mismatch.Held(type);
        // A value of another union is wrong as a whole.
        if (value is RecordValue { Type.Sum: { } sum } node
            && TypeArguments.Applied(held) is (var definition, { Count: > 0 } typeArguments)
            && (definition is null || sum.Equals(definition)))
        {
            foreach (var deep in FieldRefusals(node, typeArguments, passes))
                foreach (var wrong in Refusals(deep.Value, deep.Type, written, passes))
                    yield return wrong with { Path = [.. deep.Path, .. wrong.Path] };
            yield break;
        }

        // Each type of an and may say where inside. Only all of them together can tell that a key is not one it has.
        if (held is IntersectionType both)
        {
            if (written && Mismatch.FindUnknownKey(value, both) is { } stray) yield return stray;
            var inside = both.All
                .Select(part => Held(value, part, written, passes)
                    .Where(w => w.Trouble != Trouble.UnknownKey).ToList())
                .FirstOrDefault(found => found.Count > 0);
            foreach (var wrong in inside ?? []) yield return wrong;
            yield break;
        }

        switch (value, held)
        {
            case (FrameValue frame, NamedType { Name: "Frame", Arguments: [var applied] }) when FrameSchema.Columns(applied) is { } columns:
                if (FrameSchema.Find(frame, columns, held, passes) is { } column) yield return column;
                break;
            case (MapValue map, ShapeType shape):
                var computed = written && HasWorkedOutKey(map);
                if (written && Mismatch.FindUnknownKey(value, held) is { Path.Count: 0 } unknown) yield return unknown;
                if (!computed)
                    foreach (var entry in shape.Entries)
                        if (!entry.Optional && !map.Items.ContainsKey(new KeywordValue(entry.Key)))
                            yield return new(Trouble.MissingKey, [], value, type) { Key = new KeywordValue(entry.Key) };
                foreach (var wrong in ShapeParts(map, shape).SelectMany(Of)) yield return wrong;
                break;
            case (MapValue map, NamedType { Name: "Map", Arguments: [var key, var of] }):
                var ordered = map.Items.OrderBy(e => (e.Key.Position.Line, e.Key.Position.Column))
                    .ThenBy(e => e.Key.ToSyntax(), StringComparer.Ordinal)
                    .Select(e => (e.Key, e.Value));
                foreach (var wrong in EntryParts(ordered, key, of).SelectMany(Of)) yield return wrong;
                break;
            case (DotNetObject, NamedType { Name: DictionaryTypes.Name, Arguments: [var key, var of] })
                when DictionaryTypes.IsHeld(value, out var dictionary):
                foreach (var wrong in EntryParts(DictionaryTypes.Entries(dictionary).OrderBy(e => e.Key.ToSyntax(), StringComparer.Ordinal), key, of)
                    .SelectMany(Of)) yield return wrong;
                break;
            case (List or VectorValue or DotNetObject, TupleType tuple) when TypeRules.Items(value) is { } items:
                var all = items.ToList();
                if (all.Count != tuple.Items.Count) yield return new(Trouble.Count, [], value, tuple);
                else
                    foreach (var wrong in TupleParts(all, tuple).SelectMany(Of))
                        yield return wrong;
                break;
            // A set has no places to name, so only sequences are walked.
            case (_, NamedType { Arguments.Count: 1 } named)
                when value is not SetValue && (named.Name == "Seq" || named.Name == Container(value))
                     && TypeRules.Items(value) is { } walked:
                foreach (var wrong in ItemParts(Container(value), walked, named)!.SelectMany(Of)) yield return wrong;
                break;
        }
    }

    // A key that is worked out when the program runs may be any key.
    internal static bool HasWorkedOutKey(MapValue map) => map.Items.Keys.Any(k => k is Symbol or List);

    private static string Container(SExprBase value) => value switch
    {
        List => "List",
        VectorValue => "Vector",
        DotNetObject => "Array",
        _ => "Seq"
    };
}
