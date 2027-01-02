using System.Collections;

namespace Lispish;

/// <summary>
/// The dictionary that <c>mutable-dict</c> makes. It is a <see cref="Dictionary{TKey,TValue}"/> whose writes can be
/// checked against a type that it keeps. A write made by .NET code that sees only the base class is not checked.
/// </summary>
public sealed class MutableDictionary<TKey, TValue> : Dictionary<TKey, TValue>, IDictionary<TKey, TValue>, IDictionary
    where TKey : notnull
{
    // Gives an entry as it is to be held, or throws. Null while the dictionary keeps no type.
    internal Func<TKey, TValue, (TKey Key, TValue Value)>? Admits { get; set; }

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
            if (Admits is { } admit) (key, value) = admit(key, value);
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
        if (Admits is { } admit) (key, value) = admit(key, value);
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
