using System.Collections.Immutable;

namespace Lispish;

// What in a value, or in code, does not fit a type. What is inside is looked at first, and what holds it is refused as a
// whole only where nothing inside is.
internal static partial class Admit
{
    // What is inside: either what is already known to be wrong there, or a value that is to be looked at in its turn.
    private readonly record struct Inside(
        Mismatch? Found, SExprBase? Value = null, TypeExpr? Type = null, IReadOnlyList<PathStep>? Path = null)
    {
        public static Inside Of(Part part) => new(null, part.Value, part.Type, [part.Step]);
    }

    private static IEnumerable<Mismatch> Refusing(SExprBase value, TypeExpr type,
        Func<SExprBase, TypeExpr, IEnumerable<Inside>> inside, Func<SExprBase, TypeExpr, bool> refuses)
    {
        var found = false;
        foreach (var part in inside(value, type))
        {
            if (part.Found is { } known)
            {
                found = true;
                yield return known;
                continue;
            }

            foreach (var wrong in Refusing(part.Value!, part.Type!, inside, refuses))
            {
                found = true;
                yield return wrong with { Path = [.. part.Path!, .. wrong.Path] };
            }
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
        Refusing(value, type,
            (held, of) => written && held is Symbol or List ? [] : Held(held, of, written, passes),
            // What holds code is not yet the value that it will be.
            (held, of) => !(written && (held is Symbol or List || !Mismatch.IsData(held))) && !Accepts(held, of, passes));

    /// <summary>
    /// The items of a collection that is written out, or made by one of the language's functions, that
    /// <paramref name="refuses"/> says no value of their type can be.
    /// </summary>
    public static IEnumerable<Mismatch> WrittenRefusals(SExprBase code, TypeExpr wanted, Func<Symbol, bool> isLanguage,
        Func<SExprBase, TypeExpr, bool> refuses) =>
        WrittenParts(code, wanted, isLanguage).SelectMany(part =>
            Refusing(part.Value, part.Type, (held, of) => WrittenParts(held, of, isLanguage).Select(Inside.Of), refuses)
                .Select(wrong => wrong with { Path = [part.Step, .. wrong.Path] }));

    private static IEnumerable<Inside> Held(SExprBase value, TypeExpr type, bool written,
        Func<SExprBase, SExprBase, bool>? passes)
    {
        var held = Mismatch.Held(type);
        // A value of another union is wrong as a whole.
        if (value is RecordValue { Type.Sum: { } sum } node
            && TypeArguments.Applied(held) is (var definition, { Count: > 0 } typeArguments)
            && (definition is null || sum.Equals(definition)))
        {
            foreach (var deep in FieldRefusals(node, typeArguments, passes))
                yield return new(null, deep.Value, deep.Type, deep.Path);
            yield break;
        }

        switch (value, held)
        {
            case (FrameValue frame, NamedType { Name: "Frame", Arguments: [var applied] }) when FrameSchema.Columns(applied) is { } columns:
                if (FrameSchema.Find(frame, columns, held, passes) is { } column) yield return new(column);
                break;
            case (MapValue map, ShapeType shape):
                // A key that is worked out may be any of them.
                var computed = written && map.Items.Keys.Any(k => k is Symbol or List);
                if (written && Mismatch.FindUnknownKey(value, held) is { Path.Count: 0 } unknown) yield return new(unknown);
                if (!computed)
                    foreach (var entry in shape.Entries)
                        if (!entry.Optional && !map.Items.ContainsKey(new KeywordValue(entry.Key)))
                            yield return new(new Mismatch(Trouble.MissingKey, [], value, type) { Key = new KeywordValue(entry.Key) });
                foreach (var part in ShapeParts(map, shape)) yield return Inside.Of(part);
                break;
            case (MapValue map, NamedType { Name: "Map", Arguments: [var key, var of] }):
                // In the order written, each key before its value.
                foreach (var part in EntryParts(map, key, of)
                             .OrderBy(p => (p.Step.Key!.Position.Line, p.Step.Key.Position.Column))
                             .ThenBy(p => p.Step.Key!.ToSyntax(), StringComparer.Ordinal))
                    yield return Inside.Of(part);
                break;
            case (List or VectorValue or DotNetObject, TupleType tuple) when TypeRules.Items(value) is { } items:
                var all = items.ToList();
                if (all.Count != tuple.Items.Count) yield return new(new Mismatch(Trouble.Count, [], value, tuple));
                else
                    foreach (var part in ItemParts("Vector", all, tuple)!)
                        yield return Inside.Of(part);
                break;
            // A set has no places to name, so only sequences are walked.
            case (_, NamedType { Arguments.Count: 1 } named)
                when value is not SetValue && (named.Name == "Seq" || named.Name == Container(value))
                     && TypeRules.Items(value) is { } walked:
                foreach (var part in ItemParts(Container(value), walked, named)!) yield return Inside.Of(part);
                break;
        }
    }

    private static string Container(SExprBase value) => value switch
    {
        List => "List",
        VectorValue => "Vector",
        DotNetObject => "Array",
        _ => "Seq"
    };
}
