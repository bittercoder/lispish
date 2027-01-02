using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Lispish;

public sealed partial class Evaluator
{
    private void DefineMapsAndSets()
    {
        DefineBuiltin("hash-map", args =>
        {
            if (args.Count % 2 != 0) throw EvalException.Misused("hash-map takes keys and values in pairs");
            var map = MapValue.Empty.Items.ToBuilder();
            for (var i = 0; i < args.Count; i += 2) map[args[i]] = args[i + 1];
            return new MapValue(map.ToImmutable());
        },
            signature: ["& keys-and-values"], doc: "Makes an immutable map from keys and values in pairs, as in (hash-map :a 1 :b 2). It is the same as {:a 1 :b 2}.");
        DefineBuiltin("set", args => new SetValue(
                args is [var only] && IsSeqable(only) ? Items(only).ToImmutableHashSet() : args.ToImmutableHashSet()),
            signature: ["& items"], doc: "Makes an immutable set. A single collection gives a set of its items; anything else, a set of the arguments.");
        DefineBuiltin("hash-map?", args => Boolean(One("hash-map?", args) is MapValue),
            signature: ["x"], doc: "True if x is an immutable map.");
        DefineBuiltin("set?", args => Boolean(One("set?", args) is SetValue),
            signature: ["x"], doc: "True if x is an immutable set.");

        DefineBuiltin("assoc", args =>
        {
            if (args.Count < 3 || args.Count % 2 == 0)
                throw EvalException.Misused("assoc takes a map or vector, then keys and values in pairs");
            return args[0] switch
            {
                VectorValue vector => Marked(vector, AssocVector(vector, args), Pairs(args).Select(p => p.Item2!)),
                MapValue or NilValue => Map("assoc", args[0], 0) is var map
                    ? AssocMarked(map, WithHeldKeys(args, 2, map.Items.ContainsKey))
                    : null!,
                var other => throw Unsupported("assoc", "a map or vector", other)
            };
        },
            signature: ["coll", "& keys-and-values"], doc: "Gives another map or vector with the keys, or indexes, given the values. A vector's index may be its count, which adds to it.");
        DefineBuiltin("dissoc", args =>
        {
            if (args.Count < 1) throw EvalException.Misused("dissoc takes a map, then keys");
            var map = Map("dissoc", args[0], 0);
            // What is left still fits.
            var keys = WithHeldKeys(args, 1, map.Items.ContainsKey).Skip(1);
            return Marked(map, new MapValue(map.Items.RemoveRange(keys)), []);
        },
            signature: ["map", "& keys"], doc: "Gives another map without the keys. The map is left as it is.");
        DefineBuiltin("conj", args =>
        {
            if (args.Count < 1) throw EvalException.Misused("conj takes a collection, then what to add");
            var added = (args[0] is SetValue into ? WithHeldKeys(args, 1, into.Items.Contains) : args).Skip(1);
            return args[0] switch
            {
                MapValue map => ConjMap(map, added),
                SetValue set => Marked(set, new SetValue(set.Items.Union(added)), added),
                VectorValue vector => Marked(vector, new VectorValue(vector.Items.AddRange(added)), added),
                NilValue => Prepend(List.Empty, added),
                ISequence sequence when Sequences.IsSequence(args[0]) => Prepend(sequence, added),
                var other => throw Unsupported("conj", "a collection", other)
            };
        },
            signature: ["coll", "& items"], doc: "Gives coll with the items added: at the end of a vector, at the front of a list, or into a map or set. nil counts as an empty list.");
        DefineBuiltin("disj", args =>
        {
            if (args.Count < 1) throw EvalException.Misused("disj takes a set, then what to remove");
            return args[0] switch
            {
                SetValue set => Marked(set,
                    new SetValue(set.Items.Except(WithHeldKeys(args, 1, set.Items.Contains).Skip(1))), []),
                NilValue nil => nil,
                var other => throw Unsupported("disj", "a set", other)
            };
        },
            signature: ["set", "& items"], doc: "Gives another set without the items. The set is left as it is.");
        DefineBuiltin("keys", args => new List([.. Map("keys", One("keys", args), 0).Items.Keys]),
            signature: ["map"], doc: "A list of the keys of an immutable map, in no set order.");
        DefineBuiltin("vals", args => new List([.. Map("vals", One("vals", args), 0).Items.Values]),
            signature: ["map"], doc: "A list of the values of an immutable map, in no set order.");
        DefineBuiltin("%map-get", args =>
            args[0] switch
            {
                MapValue map => TryLookUp(map, args[1], out var value) ? value : args[2],
                _ => args[2]
            },
            signature: ["coll", "key", "default"], doc: "The value for the key in an immutable map, or the default if it is not one or has no such key.");
        // Exact, so that what distinct keeps does not depend on the order of an enum's value and its keyword.
        DefineBuiltin("%seen?", args => Boolean(((SetValue)args[0]).Items.Contains(args[1])));
        // For the error of put!, once a .NET dictionary has refused a key or a value. A part is 0 for the keys.
        DefineBuiltin("%dictionary-takes?", args => Boolean(
            HeldBy(args[0], args[1]) is not { } held || DotNet.TryConvert(args[2], held, out _)),
            signature: ["dictionary", "part", "x"], doc: "False if a .NET dictionary's type of keys or values cannot hold x.");
        DefineBuiltin("%kept-refusal", args =>
        {
            var key = ((IntValue)args[1]).Value == 0;
            if (args[0] is not DotNetObject { Value: IKeptDictionary dictionary }
                || dictionary.Refusing(args[2], key) is not { } kept)
                return NilValue.Instance;
            var part = key ? "key" : "value";
            return new VectorValue([
                new StringValue($"a {part} of type {kept.Type}{ItemRefused(kept, args[2])}"),
                new StringValue($"The dictionary was first declared with {part}s of type {kept.Type}, and keeps that type. "
                    + $"Write a {part} of that type, or use another dictionary.")
            ]);
        },
            signature: ["dictionary", "part", "x"], doc: "What was expected of a dictionary's declared key or value, and a hint, where x is not one; else nil. A part is 0 for the keys.");
        DefineBuiltin("%dictionary-wants", args => new StringValue(
            HeldBy(args[0], args[1]) is { } held
                ? DictionaryTypes.Wanted(((IntValue)args[1]).Value == 0, held)
                : ""),
            signature: ["dictionary", "part"], doc: "What a .NET dictionary's keys or values have to be.");
        DefineBuiltin("%dictionary-sized", args =>
            args[0] is DotNetObject { Value: IKeptDictionary dictionary } ? SizedValue(dictionary, args[1]) : args[1],
            signature: ["dictionary", "value"], doc: "A value read from a dictionary, with the size that its values are declared to have.");
        DefineBuiltin("%keyless", args =>
            args[0] is DotNetObject { Value: System.Collections.IEnumerable held } && KeylessSet(held.GetType()) is { } set
                ? Boolean(set)
                : NilValue.Instance,
            signature: ["x"], doc: "For a .NET set or list that has no keys, whether it is a set; else nil.");
        DefineBuiltin("%map-has?", args => Boolean(args[0] switch
        {
            MapValue map => TryLookUp(map, args[1], out _),
            SetValue set => Holds(set, args[1]),
            _ => false
        }),
            signature: ["coll", "x"], doc: "True if an immutable map has the key, or an immutable set the item. It is false for anything else.");
    }

    // The .NET type of a generic dictionary's keys or values; null where the object is not one.
    private static Type? HeldBy(SExprBase dictionary, SExprBase part) =>
        dictionary is DotNetObject { Value: System.Collections.IDictionary held }
        && held.GetType() is { IsGenericType: true } type && type.GetGenericArguments() is { Length: 2 } arguments
            ? arguments[((IntValue)part).Value == 0 ? 0 : 1]
            : null;

    // .NET holds a sized integer as the number alone, so the size comes from what the dictionary keeps or was made with.
    private static SExprBase SizedValue(IKeptDictionary dictionary, SExprBase value)
    {
        if (value is not IntValue) return value;
        if (dictionary.Keeps?.Value is { } kept) value = Sizes.Declared(value, kept.Type);
        return Sizes.Cast(value, dictionary.GetType().GetGenericArguments()[1]);
    }

    private static IEnumerable<SExprBase> Items(SExprBase collection)
    {
        for (var rest = AsSequence(collection, "set", 0); rest.TryUncons(out var first, out var next); rest = next)
            yield return first;
    }

    private static SExprBase Prepend(ISequence onto, IEnumerable<SExprBase> items) =>
        items.Aggregate((SExprBase)onto, (result, item) => Cons(item, (ISequence)result));

    private static MapValue AssocMap(MapValue map, IReadOnlyList<SExprBase> args)
    {
        var entries = map.Items.ToBuilder();
        for (var i = 1; i < args.Count; i += 2) entries[args[i]] = args[i + 1];
        return new MapValue(entries.ToImmutable());
    }

    // The test of a union in the type of a mark, made once, as most collections have no mark to carry.
    private Func<SExprBase, SExprBase, bool>? _unionTest;

    private Func<SExprBase, SExprBase, bool> UnionTest => _unionTest ??= (test, value) => Invoke(test, [value], default).IsTruthy;

    private MapValue AssocMarked(MapValue map, IReadOnlyList<SExprBase> args) => Marked(map, AssocMap(map, args), Pairs(args));

    private MapValue Marked(MapValue from, MapValue made, IEnumerable<(SExprBase, SExprBase?)> added)
    {
        Remembered.Carry(from.Items, made.Items, added, UnionTest);
        return made;
    }

    private SetValue Marked(SetValue from, SetValue made, IEnumerable<SExprBase> added)
    {
        Remembered.Carry(from.Items, made.Items, added.Select(i => (i, (SExprBase?)null)), UnionTest);
        return made;
    }

    private VectorValue Marked(VectorValue from, VectorValue made, IEnumerable<SExprBase> added)
    {
        Remembered.CarryArray(from.Items, made.Items, added, UnionTest);
        return made;
    }

    private static IEnumerable<(SExprBase, SExprBase?)> Pairs(IReadOnlyList<SExprBase> args)
    {
        for (var i = 1; i < args.Count; i += 2) yield return (args[i], args[i + 1]);
    }

    private static VectorValue AssocVector(VectorValue vector, IReadOnlyList<SExprBase> args)
    {
        var items = vector.Items.ToBuilder();
        for (var i = 1; i < args.Count; i += 2)
        {
            var index = WholeNumber(args[i], "assoc");
            if (index < 0 || index > items.Count)
                throw EvalException.Blaming(
                    $"assoc: index {index} is outside the vector, which has {items.Count} items",
                    new Blame(i, "assoc", $"an index from 0 to {items.Count}", args[i]));
            if (index == items.Count) items.Add(args[i + 1]);
            else items[(int)index] = args[i + 1];
        }

        return new VectorValue(items.ToImmutable());
    }

    private MapValue ConjMap(MapValue map, IEnumerable<SExprBase> added)
    {
        var entries = map.Items.ToBuilder();
        var argument = 0;
        foreach (var item in added)
        {
            argument++;
            switch (item)
            {
                case VectorValue { Count: 2 } entry:
                    entries[HeldAs(entry[0], entries.ContainsKey)] = entry[1];
                    break;
                case MapValue other:
                    foreach (var (key, value) in other.Items) entries[HeldAs(key, entries.ContainsKey)] = value;
                    break;
                case NilValue:
                    break;
                default:
                    throw EvalException.Blaming($"conj: a map takes entries of two items, got {item.ToSyntax()}",
                        new Blame(argument, "conj", "a vector of a key and a value, or a map", item));
            }
        }

        // Only what was added is checked: the whole dictionary is not looked through for it.
        return Marked(map, new MapValue(entries.ToImmutable()), added.SelectMany(item => item switch
        {
            VectorValue entry => [(entry[0], (SExprBase?)entry[1])],
            MapValue other => other.Items.Select(e => (e.Key, (SExprBase?)e.Value)),
            _ => []
        }));
    }

    private static EvalException Unsupported(string name, string expected, SExprBase value) => EvalException.Blaming(
        $"{name}: expected {expected}, got {value.ToSyntax()}", new Blame(0, name, expected, value));

    // ---- evaluating the literals #(...), {...} and #{...}: what they hold is code, as it is in Clojure

    private static bool IsLiteral(SExprBase code) => code is VectorValue or MapValue or SetValue;

    // What a literal holds, a map's keys each followed by its value. Anything else holds nothing.
    internal static IEnumerable<SExprBase> ItemsIn(SExprBase code) => code switch
    {
        VectorValue vector => vector.Items,
        SetValue set => set.Items,
        MapValue map => KeysAndValues(map),
        _ => []
    };

    private static IEnumerable<SExprBase> KeysAndValues(MapValue map)
    {
        foreach (var (key, value) in map.Items)
        {
            yield return key;
            yield return value;
        }
    }

    // The literal with each of its items evaluated, in the order they were written for a vector and in no set order for the
    // others. It is the same object if none of them changed, as in a literal of constants.
    private SExprBase EvalLiteral(SExprBase literal, Environment env)
    {
        switch (literal)
        {
            case VectorValue vector:
                var items = new SExprBase[vector.Count];
                var changed = false;
                for (var i = 0; i < items.Length; i++)
                {
                    items[i] = Eval(vector.Items[i], env);
                    changed |= !ReferenceEquals(items[i], vector.Items[i]);
                }

                return changed ? new VectorValue(ImmutableCollectionsMarshal.AsImmutableArray(items)) { Position = vector.Position } : vector;
            case SetValue set:
                var members = ImmutableHashSet.CreateBuilder<SExprBase>();
                changed = false;
                foreach (var item in set.Items)
                {
                    var value = Eval(item, env);
                    changed |= !ReferenceEquals(value, item);
                    if (!members.Add(value)) throw Duplicate("set", value, item);
                }

                return changed ? new SetValue(members.ToImmutable()) { Position = set.Position } : set;
            case MapValue map:
                var entries = ImmutableDictionary.CreateBuilder<SExprBase, SExprBase>();
                changed = false;
                foreach (var (key, written) in map.Items)
                {
                    var (name, value) = (Eval(key, env), Eval(written, env));
                    changed |= !ReferenceEquals(name, key) || !ReferenceEquals(value, written);
                    if (!entries.TryAdd(name, value)) throw Duplicate("map", name, key);
                }

                return changed ? new MapValue(entries.ToImmutable()) { Position = map.Position } : map;
            default:
                return literal;
        }
    }

    // The same, for a literal that holds an await.
    private async ValueTask<SExprBase> EvalLiteralAsync(SExprBase literal, Environment env)
    {
        switch (literal)
        {
            case VectorValue vector:
                var items = new SExprBase[vector.Count];
                for (var i = 0; i < items.Length; i++) items[i] = await Carry(EvalAsync(vector.Items[i], env, tail: false));
                return new VectorValue(ImmutableCollectionsMarshal.AsImmutableArray(items)) { Position = vector.Position };
            case SetValue set:
                var members = ImmutableHashSet.CreateBuilder<SExprBase>();
                foreach (var item in set.Items)
                {
                    var value = await Carry(EvalAsync(item, env, tail: false));
                    if (!members.Add(value)) throw Duplicate("set", value, item);
                }

                return new SetValue(members.ToImmutable()) { Position = set.Position };
            case MapValue map:
                var entries = ImmutableDictionary.CreateBuilder<SExprBase, SExprBase>();
                foreach (var (key, written) in map.Items)
                {
                    var name = await Carry(EvalAsync(key, env, tail: false));
                    var value = await Carry(EvalAsync(written, env, tail: false));
                    if (!entries.TryAdd(name, value)) throw Duplicate("map", name, key);
                }

                return new MapValue(entries.ToImmutable()) { Position = map.Position };
            default:
                return literal;
        }
    }

    // The literal with each item changed by the function, as when macros in it are expanded. It is the same one if no
    // item is changed.
    private static SExprBase MapLiteral(SExprBase literal, Func<SExprBase, SExprBase> change)
    {
        var changed = false;
        SExprBase Changed(SExprBase item)
        {
            var result = change(item);
            changed |= !ReferenceEquals(result, item);
            return result;
        }

        SExprBase made = literal switch
        {
            VectorValue vector => new VectorValue([.. vector.Items.Select(Changed)]) { Position = vector.Position },
            SetValue set => new SetValue([.. set.Items.Select(Changed)]) { Position = set.Position },
            MapValue map => new MapValue(map.Items.ToImmutableDictionary(e => Changed(e.Key), e => Changed(e.Value))) { Position = map.Position },
            _ => literal
        };
        return changed ? made : literal;
    }

    internal static EvalException Duplicate(string what, SExprBase value, SExprBase written) =>
        new($"The {(what == "map" ? "key" : "item")} {value.ToSyntax()} is in the {what} twice", written.Position);

    private static SExprBase One(string name, IReadOnlyList<SExprBase> args) =>
        args.Count == 1 ? args[0] : throw EvalException.Misused($"{name} takes exactly one argument");

    private static MapValue Map(string name, SExprBase value, int argument) => value switch
    {
        MapValue map => map,
        NilValue => MapValue.Empty,
        _ => throw EvalException.Blaming($"{name}: expected a map, got {value.ToSyntax()}",
            new Blame(argument, name, "hash-map", value))
    };
}
