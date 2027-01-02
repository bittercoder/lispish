using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lispish;

// Functions inside a value are held too (ADR 0014), and lazy sequences inside it are checked as they are used, by making
// the immutable parts around them again. The copies are equal to what they are copies of, so the value is too.
public sealed partial class Evaluator
{
    // The types that what a collection holds has been held to, so that one passed on in recursion is walked once. Keyed by
    // what holds the items, which the rest of a vector shares with the whole.
    private readonly ConditionalWeakTable<object, System.Collections.Generic.List<(int Start, TypeExpr Type, Environment Scope)>> _heldInside = new();

    // The last copy made of what holds some items, so that a value passed again, as a def'd one is, is not copied again.
    // One for each, as a scope is new at every call and a list of them would grow with the calls.
    private sealed record HeldCopy(int Start, TypeExpr Type, Environment Scope, string Holder, string Name, SExprBase Made);

    private readonly ConditionalWeakTable<object, HeldCopy> _heldCopies = new();

    // Whether a value of the type may hold a function that the type says something of.
    private static bool HoldsFunction(TypeExpr type) => type is FunctionType || AnyPart(type, HoldsFunction);

    // Whether there may be something inside a value to hold or to check later. A lazy sequence of containers claims them as
    // it makes them, so it has to be found wherever it is.
    private static bool Walks(TypeExpr type) => HoldsFunction(type) || HoldsCell(type);

    // The value as it is to be bound, with the function that it is, or those in it, held to their fn types.
    private SExprBase HoldAll(string holder, DeclaredParameter declared, SExprBase value, Environment scope)
    {
        value = Hold(holder, declared, value, scope);
        return Walks(declared.Type) ? HoldInside(holder, declared, value, declared.Type, scope) : value;
    }

    // One of the values inside, which is said to be at a place in what was declared.
    private SExprBase HoldItem(string holder, DeclaredParameter declared, string place, SExprBase value, TypeExpr type,
        Environment scope)
    {
        // Looked at first, as naming the place of a number would be for nothing.
        var callable = DotNet.IsFunction(value);
        if (!Walks(type) || !callable && value is not (ISequence or MapValue or SetValue)) return value;
        var inner = new DeclaredParameter($"{place} of {declared.Name}", type, type.ToString(), declared.At);
        // A lookup is left as it is, as the function made from it would not be equal to it.
        if (callable) value = Hold(holder, inner, value, scope);
        return HoldInside(holder, inner, value, type, scope);
    }

    private SExprBase HoldInside(string holder, DeclaredParameter declared, SExprBase value, TypeExpr type,
        Environment scope)
    {
        // A value nested too deeply to walk keeps the functions that far down as they are.
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) return value;

        SExprBase Of(SExprBase held, TypeExpr asked, string place) =>
            HoldItem(holder, declared, place, held, asked, scope);

        switch (value, type)
        {
            case (ISequence sequence, _) when LazyItemsOf(type) is { } lazyItem
                && Remembered.LazyEnd(sequence) is { } lazy && !IsCheckedFor(lazy, lazyItem, scope):
                return Checking(holder, declared with { Type = type, Written = type.ToString() }, value, scope, default);
            case (_, BoundedType bounded):
                return HoldInside(holder, declared, value, bounded.Type, scope);
            case (_, WhereType where):
                return HoldInside(holder, declared, value, where.Type, scope);
            case (_, IntersectionType all):
                return all.All.Aggregate(value, (held, each) => HoldInside(holder, declared, held, each, scope));
            case (_, UnionType union):
                return ChoiceToHold(value, union, scope) is { } chosen
                    ? HoldInside(holder, declared, value, chosen, scope)
                    : value;
            case (MapValue map, ShapeType shape):
                return Once(holder, declared, map, type, scope, () =>
                {
                    var items = map.Items;
                    foreach (var entry in shape.Entries)
                    {
                        var key = new KeywordValue(entry.Key);
                        if (items.TryGetValue(key, out var held)
                            && Of(held, entry.Type, $":{entry.Key}") is var made && !ReferenceEquals(made, held))
                            // SetItem keeps a value that equals the new one, as a held copy does.
                            items = items.Remove(key).Add(key, made);
                    }

                    return ReferenceEquals(items, map.Items) ? map : new MapValue(items) { Position = map.Position };
                });
            case (MapValue map, NamedType { Arguments: [_, var of] }):
                return Once(holder, declared, map, type, scope, () =>
                {
                    var items = map.Items;
                    foreach (var (key, held) in map.Items)
                        if (Of(held, of, "a value") is var made && !ReferenceEquals(made, held))
                            // SetItem keeps a value that equals the new one, as a held copy does.
                            items = items.Remove(key).Add(key, made);
                    return ReferenceEquals(items, map.Items) ? map : new MapValue(items) { Position = map.Position };
                });
            case (SetValue set, NamedType { Arguments: [var item] }):
                return Once(holder, declared, set, type, scope, () =>
                {
                    var made = set.Items.Select(held => Of(held, item, "an item")).ToArray();
                    return made.Zip(set.Items).All(p => ReferenceEquals(p.First, p.Second))
                        ? set
                        : new SetValue(set.Items.Clear().Union(made)) { Position = set.Position };
                });
            case (VectorValue vector, TupleType tuple):
                return Once(holder, declared, vector, type, scope, () =>
                    Rebuilt(vector.Items, i => i < tuple.Items.Count
                        ? Of(vector.Items[i], tuple.Items[i], $"item {i + 1}")
                        : vector.Items[i]) is { } items ? new VectorValue(items) { Position = vector.Position } : vector);
            case (VectorValue vector, NamedType { Arguments: [var item] }):
                return Once(holder, declared, vector, type, scope, () =>
                    Rebuilt(vector.Items, i => Of(vector.Items[i], item, "an item")) is { } items
                        ? new VectorValue(items) { Position = vector.Position }
                        : vector);
            case (VectorTail tail, NamedType { Arguments: [var item] }):
                return Once(holder, declared, tail, type, scope, () =>
                    Rebuilt(tail.Items, i => i < tail.Start ? tail.Items[i] : Of(tail.Items[i], item, "an item")) is { } items
                        ? new VectorTail(items, tail.Start)
                        : tail);
            case (RecordValue { Type.Sum: not null } record, _)
                when TypeArguments.Applied(type) is (_, { Count: > 0 } arguments):
                return Once(holder, declared, record, type, scope, () =>
                {
                    var values = record.Values;
                    foreach (var field in TypeArguments.Plan(record.Type, arguments))
                    {
                        var held = record.Values[field.Index];
                        var made = Of(held, field.Type, $":{record.Type.Fields[field.Index]}");
                        if (!ReferenceEquals(made, held)) values = values.SetItem(field.Index, made);
                    }

                    return values == record.Values ? record : record with { Values = values };
                });
            case (ConsSequence or List, NamedType { Arguments: [var item] }):
                return HoldSequence(holder, declared, value, type, item, scope);
            default:
                return value;
        }
    }

    // The items that are made so far, up to any that are lazy, which are held as they are made.
    private SExprBase HoldSequence(string holder, DeclaredParameter declared, SExprBase value, TypeExpr type, TypeExpr item,
        Environment scope) => Once(holder, declared, value, type, scope, () =>
    {
        var heads = new System.Collections.Generic.List<SExprBase>();
        var changed = false;
        var rest = (ISequence)value;
        // What is left may have been walked already, as where an item is consed onto what was passed before.
        while (rest is ConsSequence or List && (ReferenceEquals(rest, value) || !Walked((SExprBase)rest, type, scope))
               && rest.TryUncons(out var head, out var next))
        {
            var made = HoldItem(holder, declared, "an item", head, item, scope);
            changed |= !ReferenceEquals(made, head);
            heads.Add(made);
            rest = next;
        }

        // A cons may end in a vector or the rest of one.
        if (rest is VectorValue or VectorTail)
        {
            var tail = HoldInside(holder, declared, (SExprBase)rest, type, scope);
            changed |= !ReferenceEquals(tail, rest);
            rest = (ISequence)tail;
        }

        if (!changed) return value;
        if (value is List)
        {
            var list = (List)rest;
            for (var i = heads.Count - 1; i >= 0; i--) list = List.Cons(heads[i], list, value.Position);
            return list;
        }

        for (var i = heads.Count - 1; i >= 0; i--) rest = new ConsSequence(heads[i], rest) { Position = value.Position };
        return (SExprBase)rest;
    });

    // The one choice to hold what is inside a value to. A choice that takes it and says nothing of a function wins, and
    // with two that do there is no telling which was meant.
    private TypeExpr? ChoiceToHold(SExprBase value, UnionType union, Environment scope)
    {
        TypeExpr? found = null;
        var several = false;
        foreach (var choice in union.Choices)
        {
            if (!Fits(value, choice, scope, default)) continue;
            if (!Walks(choice)) return null;
            several = found is not null;
            found ??= choice;
        }

        return several ? null : found;
    }

    // What make gives for the type, which is the value itself if what it holds has been through here before.
    private SExprBase Once(string holder, DeclaredParameter declared, SExprBase value, TypeExpr type, Environment scope,
        Func<SExprBase> make)
    {
        if (Walked(value, type, scope)) return value;
        var (given, start) = HeldBy(value);
        // The names are asked as the held functions in a copy say them when they refuse a call.
        if (_heldCopies.TryGetValue(given, out var copy) && copy.Start == start && ReferenceEquals(copy.Type, type)
            && ReferenceEquals(copy.Scope, scope) && copy.Holder == holder && copy.Name == declared.Name)
            return copy.Made;

        var made = make();
        if (!ReferenceEquals(made, value))
            _heldCopies.AddOrUpdate(given, new(start, type, scope, holder, declared.Name, made));
        var (first, from) = HeldBy(made);
        Remember(first, from, type);
        // The rest of a list or a cons is a value of its own, which recursion passes on.
        var chain = made;
        while (chain is ConsSequence cons)
        {
            chain = (SExprBase)cons.Tail;
            if (Walked(chain, type, scope)) return made;
            var (next, at) = HeldBy(chain);
            Remember(next, at, type);
        }

        if (chain is List list)
            for (var rest = list; rest.Count > 1 && !Walked(rest.Rest, type, scope); rest = rest.Rest)
                Remember(rest.Rest, 0, type);
        return made;

        void Remember(object held, int at, TypeExpr of)
        {
            var seen = _heldInside.GetValue(held, _ => []);
            lock (seen) seen.Add((at, of, scope));
        }
    }

    // The scope is asked too, as a test is run where the type was declared.
    private bool Walked(SExprBase value, TypeExpr type, Environment scope)
    {
        var (key, start) = HeldBy(value);
        if (!_heldInside.TryGetValue(key, out var done)) return false;
        lock (done)
            return done.Exists(d => d.Start <= start && ReferenceEquals(d.Type, type) && ReferenceEquals(d.Scope, scope));
    }

    // What holds the items of a collection, and where in it they start.
    private static (object Key, int Start) HeldBy(SExprBase value) => value switch
    {
        MapValue map => (map.Items, 0),
        SetValue set => (set.Items, 0),
        VectorValue vector => (ImmutableCollectionsMarshal.AsArray(vector.Items)!, 0),
        VectorTail tail => (ImmutableCollectionsMarshal.AsArray(tail.Items)!, tail.Start),
        RecordValue record => (ImmutableCollectionsMarshal.AsArray(record.Values)!, 0),
        _ => (value, 0)
    };

    private static ImmutableArray<SExprBase>? Rebuilt(ImmutableArray<SExprBase> items, Func<int, SExprBase> made)
    {
        SExprBase[]? copy = null;
        for (var i = 0; i < items.Length; i++)
        {
            var held = made(i);
            if (ReferenceEquals(held, items[i])) continue;
            copy ??= [.. items];
            copy[i] = held;
        }

        return copy is null ? null : ImmutableCollectionsMarshal.AsImmutableArray(copy);
    }
}
