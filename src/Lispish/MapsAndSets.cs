using System.Collections.Immutable;

namespace Lispish;

/// <summary>
/// A map of keys to values that never changes: <c>{:a 1 :b 2}</c> or <c>(hash-map :a 1 :b 2)</c>. <c>assoc</c> and <c>dissoc</c>
/// give another map and leave this one as it is. As a sequence it is its entries, each a two item vector, in no set order.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record MapValue(ImmutableDictionary<SExprBase, SExprBase> Items) : SExprBase
{
    public static readonly MapValue Empty = new(ImmutableDictionary<SExprBase, SExprBase>.Empty);

    public int Count => Items.Count;

    public ISequence Entries() => MapsAndSets.Sequence(Items.Select(e => (SExprBase)VectorValue.Of([e.Key, e.Value])));

    public bool Equals(MapValue? other) =>
        other is not null && Count == other.Count
        && Items.All(e => other.Items.TryGetValue(e.Key, out var value) && Sequences.AreEqual(e.Value, value));

    public override int GetHashCode() => Count;

    public override string ToSyntax() =>
        "{" + string.Join(" ", Items.Select(e => e.Key.ToSyntax() + " " + e.Value.ToSyntax())) + "}";
}

/// <summary>A set of values that never changes, each held once: <c>#{1 2 3}</c> or <c>(set 1 2 3)</c>.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record SetValue(ImmutableHashSet<SExprBase> Items) : SExprBase
{
    public static readonly SetValue Empty = new(ImmutableHashSet<SExprBase>.Empty);

    public int Count => Items.Count;

    public ISequence Members() => MapsAndSets.Sequence(Items);

    public bool Equals(SetValue? other) => other is not null && Count == other.Count && Items.SetEquals(other.Items);

    public override int GetHashCode() => Count;

    public override string ToSyntax() => "#{" + string.Join(" ", Items.Select(i => i.ToSyntax())) + "}";
}

internal static class MapsAndSets
{
    /// <summary>The items as a sequence that reads them once, however they were produced.</summary>
    public static ISequence Sequence(IEnumerable<SExprBase> items)
    {
        var all = items.ToImmutableArray();
        return all.IsEmpty ? List.Empty : new VectorTail(all, 0);
    }
}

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
            signature: "& keys-and-values", doc: "Makes an immutable map from keys and values in pairs, as in (hash-map :a 1 :b 2). It is the same as {:a 1 :b 2}.");
        DefineBuiltin("set", args => new SetValue(args.ToImmutableHashSet()),
            signature: "& items", doc: "Makes an immutable set of the items, each held once. It is the same as #{1 2 3}.");
        DefineBuiltin("hash-map?", args => Boolean(One("hash-map?", args) is MapValue),
            signature: "x", doc: "True if x is an immutable map.");
        DefineBuiltin("set?", args => Boolean(One("set?", args) is SetValue),
            signature: "x", doc: "True if x is an immutable set.");

        DefineBuiltin("assoc", args =>
        {
            if (args.Count < 3 || args.Count % 2 == 0)
                throw EvalException.Misused("assoc takes a map, then keys and values in pairs");
            var map = Map("assoc", args[0], 0).Items.ToBuilder();
            for (var i = 1; i < args.Count; i += 2) map[args[i]] = args[i + 1];
            return new MapValue(map.ToImmutable());
        },
            signature: "map & keys-and-values", doc: "Gives another map with the keys given the values, in pairs. The map is left as it is.");
        DefineBuiltin("dissoc", args =>
        {
            if (args.Count < 1) throw EvalException.Misused("dissoc takes a map, then keys");
            return new MapValue(Map("dissoc", args[0], 0).Items.RemoveRange(args.Skip(1)));
        },
            signature: "map & keys", doc: "Gives another map without the keys. The map is left as it is.");
        DefineBuiltin("conj", args =>
        {
            if (args.Count < 1) throw EvalException.Misused("conj takes a map or set, then what to add");
            switch (args[0])
            {
                case MapValue map:
                    var entries = map.Items.ToBuilder();
                    for (var i = 1; i < args.Count; i++)
                    {
                        if (args[i] is not VectorValue { Count: 2 } entry)
                            throw new EvalException($"conj: a map takes entries of two items, got {args[i].ToSyntax()}", default);
                        entries[entry[0]] = entry[1];
                    }

                    return new MapValue(entries.ToImmutable());
                case SetValue set:
                    return new SetValue(set.Items.Union(args.Skip(1)));
                default:
                    throw new EvalException($"conj: expected a map or set, got {args[0].ToSyntax()}", default);
            }
        },
            signature: "coll & items", doc: "Gives a map with entries added, each a vector of a key and a value, or a set with items added. The original is left as it is.");
        DefineBuiltin("disj", args =>
        {
            if (args.Count < 1) throw EvalException.Misused("disj takes a set, then what to remove");
            return args[0] is SetValue set
                ? new SetValue(set.Items.Except(args.Skip(1)))
                : throw new EvalException($"disj: expected a set, got {args[0].ToSyntax()}", default);
        },
            signature: "set & items", doc: "Gives another set without the items. The set is left as it is.");
        DefineBuiltin("keys", args => new List([.. Map("keys", One("keys", args), 0).Items.Keys]),
            signature: "map", doc: "A list of the keys of an immutable map, in no set order.");
        DefineBuiltin("vals", args => new List([.. Map("vals", One("vals", args), 0).Items.Values]),
            signature: "map", doc: "A list of the values of an immutable map, in no set order.");
        DefineBuiltin("%map-get", args =>
            args[0] switch
            {
                MapValue map => map.Items.TryGetValue(args[1], out var value) ? value : args[2],
                _ => args[2]
            },
            signature: "coll key default", doc: "The value for the key in an immutable map, or the default if it is not one or has no such key.");
        DefineBuiltin("%map-has?", args => Boolean(args[0] switch
        {
            MapValue map => map.Items.ContainsKey(args[1]),
            SetValue set => set.Items.Contains(args[1]),
            _ => false
        }),
            signature: "coll x", doc: "True if an immutable map has the key, or an immutable set the item. It is false for anything else.");
    }

    // ---- evaluating the literals #(...), {...} and #{...}: what they hold is code, as it is in Clojure

    private static bool IsLiteral(SExprBase code) => code is VectorValue or MapValue or SetValue;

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

                return changed ? new VectorValue([.. items]) { Position = vector.Position } : vector;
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
                return new VectorValue([.. items]) { Position = vector.Position };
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
