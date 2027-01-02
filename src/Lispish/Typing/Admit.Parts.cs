namespace Lispish;

// Which type each part of a collection has to be of, for the walks of deep values, of what is wrong and of what is written.
internal static partial class Admit
{
    private readonly record struct Part(PathStep Step, SExprBase Value, TypeExpr Type);

    // The items of a collection of the kind named, or null where the type says nothing of each of them.
    private static IEnumerable<Part>? ItemParts(string container, IEnumerable<SExprBase> items, TypeExpr wanted) =>
        wanted switch
        {
            NamedType { Arguments: [var item] } named when named.Name == container || named.Name == "Seq" =>
                // A set has no places to name.
                items.Select((held, i) => new Part(new(container == "Set" ? -1 : i), held, item)),
            TupleType tuple when container == "Vector" && items.Count() == tuple.Items.Count => TupleParts(items, tuple),
            _ => null
        };

    // The items are to be as many as the tuple's.
    private static IEnumerable<Part> TupleParts(IEnumerable<SExprBase> items, TupleType tuple) =>
        items.Select((held, i) => new Part(new(i), held, tuple.Items[i]));

    private static IEnumerable<Part> EntryParts(IEnumerable<(SExprBase Key, SExprBase Value)> entries,
        TypeExpr key, TypeExpr value)
    {
        foreach (var entry in entries)
        {
            yield return new(new(0, entry.Key, IsKey: true), entry.Key, key);
            yield return new(new(0, entry.Key), entry.Value, value);
        }
    }

    // What the map has of the shape's keys, in the shape's order.
    private static IEnumerable<Part> ShapeParts(MapValue map, ShapeType shape)
    {
        foreach (var entry in shape.Entries)
        {
            var key = new KeywordValue(entry.Key);
            if (map.Items.TryGetValue(key, out var held)) yield return new(new(0, key), held, entry.Type);
        }
    }

    // The parts of code that builds a collection: a written literal, or a call to list, vector, set or hash-map.
    private static IEnumerable<Part> WrittenParts(SExprBase code, TypeExpr wanted, Func<Symbol, bool> isLanguage)
    {
        wanted = Mismatch.Held(wanted);

        IEnumerable<Part> Sequence(string container, IEnumerable<SExprBase> items) =>
            ItemParts(container, items, wanted) ?? [];

        IEnumerable<Part> Entries(IEnumerable<(SExprBase Key, SExprBase Value)> entries) =>
            wanted switch
            {
                NamedType { Name: "Map" or "Seq", Arguments: [var key, var value] } => EntryParts(entries, key, value),
                ShapeType shape => entries.SelectMany(e => shape.Entries
                    .Where(entry => e.Key is KeywordValue keyword && keyword.Name == entry.Key)
                    .Select(entry => new Part(new(0, e.Key), e.Value, entry.Type))),
                _ => []
            };

        switch (code)
        {
            case VectorValue vector: return Sequence("Vector", vector.Items);
            case SetValue set: return Sequence("Set", set.Items);
            case MapValue map: return Entries(map.Items.Select(e => (e.Key, e.Value)));
            case List { Count: > 1, First: Symbol { Name: "atom" or "tref" } head } cell
                when isLanguage(head) && wanted is NamedType { Name: "Atom" or "TRef", Arguments: [var held] } holder
                     && holder.Name.Equals(head.Name, StringComparison.OrdinalIgnoreCase):
                return [new(new(-1) { IntoCell = true }, cell[1], held)];
            // The entries written in a mutable-dict, after its types if it has them.
            case List { Count: > 1, First: Symbol { Name: "mutable-dict" } head } dict
                when isLanguage(head) && wanted is NamedType { Name: DictionaryTypes.Name, Arguments: [var key, var value] }:
                return EntryParts(dict.Rest.Skip(DictionaryTypes.Written([.. dict]) is null ? 0 : 1).OfType<List>().Where(e => e.Count == 2)
                    .Select(e => (e[0], e[1])), key, value);
            case List { Count: > 1, First: Symbol head } call:
                var made = head.Name switch
                {
                    "list" => "List",
                    "vector" => "Vector",
                    "set" => "Set",
                    "hash-map" => "Map",
                    _ => null
                };
                // A function of the program's may have one of these names.
                if (made is null || !isLanguage(head)) return [];
                var arguments = call.Rest.ToArray();
                // One collection given to set is what holds its items.
                if (made == "Set" && arguments is [var only])
                    return only is VectorValue held ? Sequence("Set", held.Items) : [];
                return made == "Map"
                    // Only the last of a key that is written twice is kept.
                    ? Entries(arguments.Chunk(2)
                        .Where((pair, i) => pair.Length == 2 && !(TypeSyntax.IsLiteral(pair[0])
                            && arguments.Chunk(2).Skip(i + 1).Any(later => later[0].Equals(pair[0]))))
                        .Select(pair => (pair[0], pair[1])))
                    : Sequence(made, arguments);
            default: return [];
        }
    }
}
