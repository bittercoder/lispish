using System.Collections;

namespace Lispish;

// The types that a dictionary keeps for its keys and values (ADR 0013), each null until one is declared. Write gives a
// value as it is to be held, or throws; it takes the operation, which argument of it the value is and whether it is a
// key. Admits only asks.
internal sealed record DictionaryKeeps(
    KeptType? Key, KeptType? Value, Func<KeptType, SExprBase, string, int, bool, SExprBase> Write, Func<KeptType, SExprBase, bool> Admits);

internal interface IKeptDictionary : IDictionary
{
    DictionaryKeeps? Keeps { get; }

    // Keeps the types, unless what it keeps is no longer what was seen.
    bool Keep(DictionaryKeeps? seen, DictionaryKeeps keeps);

    // Gives the entries that are already held as writes of them would, where .NET's types can hold what that gives.
    void HoldAsWritten();

    // The type that refuses the value as a key or a value, or null where nothing does.
    KeptType? Refusing(SExprBase given, bool key);
}

/// <summary>
/// The dictionary that <c>mutable-dict</c> makes. It is a <see cref="Dictionary{TKey,TValue}"/> whose writes can be
/// checked against a type that it keeps. A write made by .NET code that sees only the base class is not checked.
/// </summary>
public sealed class MutableDictionary<TKey, TValue> : Dictionary<TKey, TValue>, IDictionary<TKey, TValue>, IKeptDictionary
    where TKey : notnull
{
    // Gives an entry as it is to be held, or throws. Null while the dictionary keeps no type.
    internal Func<TKey, TValue, (TKey Key, TValue Value)>? Admits { get; set; }

    private DictionaryKeeps? _keeps;

    DictionaryKeeps? IKeptDictionary.Keeps => Volatile.Read(ref _keeps);

    bool IKeptDictionary.Keep(DictionaryKeeps? seen, DictionaryKeeps keeps)
    {
        if (!ReferenceEquals(Interlocked.CompareExchange(ref _keeps, keeps, seen), seen)) return false;
        Admits = (key, value) => Entry(".Add", key, value);
        return true;
    }

    private (TKey, TValue) Entry(string operation, TKey key, TValue value) => _keeps is { } keeps
        // The key and the value of set! are counted from nothing, as its place holds them.
        ? (Held(keeps, keeps.Key, key, operation, operation == "set!" ? 0 : 1, true),
            Held(keeps, keeps.Value, value, operation, operation == "set!" ? 1 : 2, false))
        : (key, value);

    void IKeptDictionary.HoldAsWritten()
    {
        if (_keeps is not { } keeps) return;
        foreach (var (key, value) in this.ToArray())
        {
            // A key that .NET holds as it is written stays so, as it is looked up that way.
            var heldKey = typeof(TKey) == typeof(object) ? key : Stored(keeps.Key, key);
            var heldValue = Stored(keeps.Value, value);
            if (!Equals(heldKey, key)) Remove(key);
            base[heldKey] = heldValue;
        }

        static T Stored<T>(KeptType? kept, T raw)
        {
            if (kept is null) return raw;
            var given = DotNet.ToLispish(raw);
            var held = Evaluator.AsHeld(given, kept);
            return !ReferenceEquals(held, given) && DotNet.TryConvert(held, typeof(T), out var converted)
                ? (T)converted.Value!
                : raw;
        }
    }

    KeptType? IKeptDictionary.Refusing(SExprBase given, bool key) =>
        _keeps is { } keeps && (key ? keeps.Key : keeps.Value) is { } kept && !keeps.Admits(kept, given) ? kept : null;

    private static T Held<T>(DictionaryKeeps keeps, KeptType? kept, T raw, string operation, int argument,
        bool isKey)
    {
        if (kept is null) return raw;
        var given = DotNet.ToLispish(raw);
        var held = keeps.Write(kept, given, operation, argument, isKey);
        // A key that .NET holds as it is written stays so, as it is looked up that way.
        if (ReferenceEquals(held, given) || isKey && typeof(T) == typeof(object)) return raw;
        if (DotNet.TryConvert(held, typeof(T), out var converted)) return (T)converted.Value!;
        // A keyword that has been found to name an enum's value stays a keyword where .NET holds keywords.
        if (given is KeywordValue) return raw;
        throw new EvalException(
            $"{operation}: .NET holds this dictionary's entries as {DotNet.NameOf(typeof(T))}, which cannot hold {held.ToSyntax()}",
            default);
    }

    /// <summary>Makes an empty dictionary.</summary>
    public MutableDictionary() { }

    /// <summary>Makes an empty dictionary that compares keys with <paramref name="comparer"/>.</summary>
    public MutableDictionary(IEqualityComparer<TKey>? comparer) : base(comparer) { }

    /// <summary>The value for a key. Setting it adds the key or replaces its value.</summary>
    public new TValue this[TKey key]
    {
        get => base[key];
        set
        {
            if (_keeps is not null) (key, value) = Entry("set!", key, value);
            else if (Admits is { } admit) (key, value) = admit(key, value);
            base[key] = value;
        }
    }

    /// <summary>Adds a key that the dictionary does not have.</summary>
    public new void Add(TKey key, TValue value)
    {
        if (Admits is { } admit) (key, value) = admit(key, value);
        base.Add(key, value);
    }

    /// <summary>Adds a key if the dictionary does not have it, and says whether it did.</summary>
    public new bool TryAdd(TKey key, TValue value)
    {
        if (_keeps is not null) (key, value) = Entry(".TryAdd", key, value);
        else if (Admits is { } admit) (key, value) = admit(key, value);
        return base.TryAdd(key, value);
    }

    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);

    object? IDictionary.this[object key]
    {
        get => key is TKey known && TryGetValue(known, out var value) ? value : null;
        set => this[Given<TKey>(key)] = Given<TValue>(value);
    }

    void IDictionary.Add(object key, object? value) => Add(Given<TKey>(key), Given<TValue>(value));

    // As Dictionary does for what comes through the untyped interface.
    private static T Given<T>(object? item) => item switch
    {
        T held => held,
        null when default(T) is null => default!,
        _ => throw new ArgumentException($"The value \"{item}\" is not of type {DotNet.NameOf(typeof(T))}.")
    };
}
