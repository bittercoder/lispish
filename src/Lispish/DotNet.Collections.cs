using System.Collections;

namespace Lispish;

// Makes the collections that dict and hash-set ask for.
internal static partial class DotNet
{
    public static SExprBase MakeDictionary(
        Type? keyType, Type? valueType, IReadOnlyList<(SExprBase Key, SExprBase Value)> entries)
    {
        keyType ??= SharedType(entries.Select(e => e.Key));
        valueType ??= SharedType(entries.Select(e => e.Value));
        var type = typeof(Dictionary<,>).MakeGenericType(keyType, valueType);
        var dictionary = (IDictionary)Activator.CreateInstance(type)!;
        foreach (var (key, value) in entries)
        {
            var converted = ItemAs(key, keyType, "dict") ?? throw new EvalException("dict: a key cannot be nil", default);
            if (dictionary.Contains(converted))
                throw new EvalException($"dict: the key {key.ToSyntax()} is given twice", default);
            dictionary.Add(converted, ItemAs(value, valueType, "dict"));
        }

        return new DotNetObject(dictionary);
    }

    public static SExprBase MakeHashSet(Type? type, IReadOnlyList<SExprBase> items)
    {
        type ??= SharedType(items);
        var converted = Array.CreateInstance(type, items.Count);
        for (var i = 0; i < items.Count; i++) converted.SetValue(ItemAs(items[i], type, "hash-set"), i);
        return new DotNetObject(Activator.CreateInstance(typeof(HashSet<>).MakeGenericType(type), converted)!);
    }

    private static object? ItemAs(SExprBase value, Type type, string form) =>
        TryConvert(value, type, out var converted)
            ? converted.Value
            : throw new EvalException($"{form}: {value.ToSyntax()} is not a {NameOf(type)}", default);

    // The .NET type that all the values have, or object. A nil fits any type that is not a value type, and a Lispish
    // value with no .NET equivalent, such as a keyword, is held as an object.
    private static Type SharedType(IEnumerable<SExprBase> values)
    {
        var natural = values.Select(Natural).ToArray();
        var types = natural.OfType<object>().Select(v => v.GetType()).Distinct().ToArray();
        return types is [var only] && !typeof(SExprBase).IsAssignableFrom(only)
            && (!only.IsValueType || !natural.Contains(null))
                ? only
                : typeof(object);
    }
}
