using System.Collections;

namespace Lispish;

// Makes the collections that mutable-dict and mutable-set ask for.
internal static partial class DotNet
{
    public static SExprBase MakeDictionary(
        Type? keyType, Type? valueType, IReadOnlyList<(SExprBase Key, SExprBase Value)> entries)
    {
        keyType ??= SharedType(entries.Select(e => e.Key));
        valueType ??= SharedType(entries.Select(e => e.Value));
        RequireItemType(keyType, "mutable-dict");
        RequireItemType(valueType, "mutable-dict");
        var type = typeof(MutableDictionary<,>).MakeGenericType(keyType, valueType);
        var dictionary = (IDictionary)Activator.CreateInstance(type)!;
        for (var i = 0; i < entries.Count; i++)
        {
            var (key, value) = entries[i];
            var converted = ItemAs(key, keyType, "mutable-dict", 2 * i) 
                ?? throw BadKey("mutable-dict: a key cannot be nil", key, 2 * i, "Nil key", "this key is nil");
            if (dictionary.Contains(converted))
                throw BadKey($"mutable-dict: the key {key.ToSyntax()} is given twice", key, 2 * i,
                    "Duplicate key", "this key is already in the dict");
            dictionary.Add(converted, ItemAs(value, valueType, "mutable-dict", 2 * i + 1));
        }

        return new DotNetObject(dictionary);
    }

    private static EvalException BadKey(string message, SExprBase key, int argument, string title, string note) =>
        EvalException.Blaming(message, new Blame(argument, "mutable-dict", "", key) { Fault = (title, note) });

    public static SExprBase MakeHashSet(Type? type, IReadOnlyList<SExprBase> items)
    {
        type ??= SharedType(items);
        RequireItemType(type, "mutable-set");
        var converted = Array.CreateInstance(type, items.Count);
        for (var i = 0; i < items.Count; i++) converted.SetValue(ItemAs(items[i], type, "mutable-set", i), i);
        return new DotNetObject(Activator.CreateInstance(typeof(HashSet<>).MakeGenericType(type), converted)!);
    }

    private static void RequireItemType(Type type, string form)
    {
        if (type == typeof(void) || type.IsByRefLike || type.IsPointer || type.ContainsGenericParameters)
            throw new EvalException($"{form}: {NameOf(type)} cannot be the type of an item", default);
    }

    // Lispish's own dictionary is shown, and shared as an item type, as the .NET one that it is.
    internal static Type Unmarked(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(MutableDictionary<,>) ? type.BaseType! : type;

    // The class of a value, or the nearest one above it that Lispish code could name.
    private static Type VisibleType(object value)
    {
        var type = Unmarked(value.GetType());
        while (!type.IsVisible) type = type.BaseType!;
        return type;
    }

    // The argument is which of the form's keys, values or items this is.
    private static object? ItemAs(SExprBase value, Type type, string form, int argument) =>
        TryConvert(value, type, out var converted)
            ? converted.Value
            : throw EvalException.Blaming($"{form}: {value.ToSyntax()} is not a {NameOf(type)}",
                new Blame(argument, form, Blame.TypeName(type), value) { Sort = "form" });

    // The .NET type that all the values have, or object. A nil fits any type that is not a value type, and a Lispish
    // value with no .NET equivalent, such as a keyword, is held as an object.
    private static Type SharedType(IEnumerable<SExprBase> values)
    {
        var natural = values.Select(Natural).ToArray();
        var types = natural.OfType<object>().Select(VisibleType).Distinct().ToArray();
        return types is [var only] && !typeof(SExprBase).IsAssignableFrom(only)
            && (!only.IsValueType || !natural.Contains(null))
                ? only
                : typeof(object);
    }
}
