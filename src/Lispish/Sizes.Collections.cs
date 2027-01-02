using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lispish;

// The sizes of what an immutable value holds. A value that needs a size is copied, as the one given is not changed. A
// mutable value is never copied, so its items have the sizes that they were written with.
internal static partial class Sizes
{
    private sealed record Walked(TypeExpr Type, SExprBase Result);

    // What a value came to for a type, so that it is walked and copied once. A copy is listed as itself. A collection
    // made from one, as conj makes, is another object and is not listed.
    private static readonly ConditionalWeakTable<SExprBase, Walked> Seen = new();

    // A value that has been found to fit a type, with the sizes that the type asks for. The same object where none is
    // needed.
    internal static SExprBase Apply(SExprBase value, TypeExpr type)
    {
        if (value is IntValue or ByteValue) return Declared(value, type);
        if (value is not (List or ConsSequence or VectorValue or VectorTail or SetValue or MapValue or RecordValue))
            return value;
        // The empty ones are shared and never die, so listing one would keep its type alive with it.
        if (value is List { IsEmpty: true } or VectorValue { Items.IsEmpty: true } or SetValue { Count: 0 }
            or MapValue { Count: 0 })
            return value;
        if (Seen.TryGetValue(value, out var known) && (ReferenceEquals(known.Type, type) || known.Type.Equals(type))) return known.Result;
        // Further down than the stack goes, values are left as they are.
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) return value;

        var asks = Asks(type);
        // Asking of a generic record's type allocates, so that a record is listed even where its type asks for no size.
        if (!asks && value is not RecordValue) return value;

        var result = asks ? Within(value, type) : value;
        Seen.AddOrUpdate(value, new(type, result));
        if (!ReferenceEquals(result, value)) Seen.AddOrUpdate(result, new(type, result));
        return result;
    }

    // Whether the type names a sized integer anywhere.
    private static bool Asks(TypeExpr type) => type switch
    {
        NamedType { Arguments.Count: 0 } named => Named(named.Name) != IntSize.None,
        NamedType named => Any(named.Arguments),
        BoundedType bounded => Asks(bounded.Type),
        WhereType where => Asks(where.Type),
        UnionType union => Any(union.Choices),
        TupleType tuple => Any(tuple.Items),
        ShapeType shape => AnyEntry(shape),
        _ => TypeArguments.Applied(type) is (_, var arguments) && Any(arguments)
    };

    private static bool Any(IReadOnlyList<TypeExpr> types)
    {
        for (var i = 0; i < types.Count; i++)
            if (Asks(types[i]))
                return true;
        return false;
    }

    private static bool AnyEntry(ShapeType shape)
    {
        for (var i = 0; i < shape.Entries.Count; i++)
            if (Asks(shape.Entries[i].Type))
                return true;
        return false;
    }

    // The arrays of vectors whose items all have their sizes, so that what is left of one is not walked again.
    private static readonly ConditionalWeakTable<SExprBase[], TypeExpr> SizedArrays = new();

    // A list or sequence is walked only as far as a cell that has been walked, so that going down one with rest is not
    // quadratic.
    private static SExprBase Cells(SExprBase sequence, TypeExpr type, TypeExpr item)
    {
        var cells = new System.Collections.Generic.Stack<SExprBase>();
        var end = sequence;
        Walked? known = null;
        while (end is ConsSequence or List { IsEmpty: false }
               && !(Seen.TryGetValue(end, out known) && known.Type.Equals(type)))
        {
            cells.Push(end);
            known = null;
            end = end is List list ? list.Rest : (SExprBase)((ConsSequence)end).Tail;
        }

        var tail = known?.Result ?? (end is VectorValue or VectorTail ? Apply(end, type) : end);
        var changed = !ReferenceEquals(tail, end);
        while (cells.TryPop(out var cell))
        {
            var head = cell is List list ? list.First : ((ConsSequence)cell).Head;
            var sized = Apply(head, item);
            changed |= !ReferenceEquals(sized, head);
            var result = !changed ? cell
                : tail is List rest ? List.Cons(sized, rest, cell.Position)
                : new ConsSequence(sized, (ISequence)tail) { Position = cell.Position };
            Seen.AddOrUpdate(cell, new(type, result));
            if (changed) Seen.AddOrUpdate(result, new(type, result));
            tail = result;
        }

        return tail;
    }

    // The items of a vector from a place on, or null where none changes.
    private static SExprBase[]? Items(ImmutableArray<SExprBase> items, int start, TypeExpr item)
    {
        var array = ImmutableCollectionsMarshal.AsArray(items)!;
        if (SizedArrays.TryGetValue(array, out var sizedFor) && sizedFor.Equals(item)) return null;
        SExprBase[]? copy = null;
        for (var i = start; i < array.Length; i++) Put(ref copy, array, i, Apply(array[i], item));
        if (start == 0) SizedArrays.AddOrUpdate(copy ?? array, item);
        return copy;
    }

    private static SExprBase Within(SExprBase value, TypeExpr type)
    {
        switch (value, type)
        {
            case (_, BoundedType bounded): return Within(value, bounded.Type);
            case (_, WhereType where): return Within(value, where.Type);
            case (_, UnionType union):
                return Only(value, union) is { } only ? Within(value, only) : value;
            case (RecordValue { Type.Sum: not null } record, _) when TypeArguments.Applied(type) is (_, var arguments):
            {
                SExprBase[]? values = null;
                foreach (var field in TypeArguments.Plan(record.Type, arguments))
                    Put(ref values, record.Values, field.Index, Apply(record.Values[field.Index], field.Type));
                return values is null ? value : new RecordValue(record.Type, [.. values]) { Position = value.Position };
            }
            case (VectorValue vector, TupleType tuple):
            {
                SExprBase[]? items = null;
                for (var i = 0; i < vector.Items.Length && i < tuple.Items.Count; i++)
                    Put(ref items, vector.Items, i, Apply(vector.Items[i], tuple.Items[i]));
                return items is null ? value : new VectorValue([.. items]) { Position = value.Position };
            }
            case (VectorValue vector, NamedType { Arguments: [var item] }):
                return Items(vector.Items, 0, item) is { } sizedItems
                    ? new VectorValue(ImmutableCollectionsMarshal.AsImmutableArray(sizedItems)) { Position = value.Position }
                    : value;
            case (VectorTail rest, NamedType { Arguments: [var item] }):
                return Items(rest.Items, rest.Start, item) is { } sizedRest
                    ? new VectorTail(ImmutableCollectionsMarshal.AsImmutableArray(sizedRest), rest.Start) { Position = value.Position }
                    : value;
            case (List or ConsSequence, NamedType { Arguments: [var item] }):
                return Cells(value, type, item);
            case (List list, TupleType tuple):
            {
                var given = list.ToArray();
                SExprBase[]? items = null;
                for (var i = 0; i < given.Length && i < tuple.Items.Count; i++)
                    Put(ref items, given, i, Apply(given[i], tuple.Items[i]));
                return items is null ? value : new List(items) { Position = value.Position };
            }
            case (SetValue set, NamedType { Arguments: [var item] }):
            {
                var items = set.Items;
                foreach (var held in set.Items)
                {
                    var sized = Apply(held, item);
                    // Taken out first, as the two are equal and adding would keep the one that is there.
                    if (!ReferenceEquals(sized, held)) items = items.Remove(held).Add(sized);
                }

                return ReferenceEquals(items, set.Items) ? value : set with { Items = items };
            }
            case (MapValue map, ShapeType shape):
            {
                var entries = map.Items;
                foreach (var entry in shape.Entries)
                {
                    var key = new KeywordValue(entry.Key);
                    if (!map.Items.TryGetValue(key, out var held)) continue;
                    var sized = Apply(held, entry.Type);
                    if (!ReferenceEquals(sized, held)) entries = entries.Remove(key).Add(key, sized);
                }

                return ReferenceEquals(entries, map.Items) ? value : map with { Items = entries };
            }
            case (MapValue map, NamedType { Arguments: [var keyType, var valueType] }):
            {
                var entries = map.Items;
                foreach (var (key, held) in map.Items)
                {
                    var (sizedKey, sized) = (Apply(key, keyType), Apply(held, valueType));
                    if (!ReferenceEquals(sizedKey, key) || !ReferenceEquals(sized, held))
                        entries = entries.Remove(key).Add(sizedKey, sized);
                }

                return ReferenceEquals(entries, map.Items) ? value : map with { Items = entries };
            }
            default: return value;
        }
    }

    // Copies the items the first time one changes.
    private static void Put(ref SExprBase[]? copy, IReadOnlyList<SExprBase> items, int index, SExprBase sized)
    {
        if (ReferenceEquals(sized, items[index])) return;
        copy ??= [.. items];
        copy[index] = sized;
    }

    // The one choice of an (or ...) that takes the value, or null where none or several do.
    private static TypeExpr? Only(SExprBase value, UnionType union)
    {
        TypeExpr? only = null;
        // Indexed, as an enumerator would be allocated at every call.
        for (var i = 0; i < union.Choices.Count; i++)
        {
            // With no tests, as Admit marks what it takes to have passed the ones it is given.
            if (!Admit.Accepts(value, union.Choices[i])) continue;
            if (only is not null) return null;
            only = union.Choices[i];
        }

        return only;
    }
}
