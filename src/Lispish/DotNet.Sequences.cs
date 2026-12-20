using System.Reflection;

namespace Lispish;

// A list or lazy sequence given to a parameter that takes a collection is converted element by element, to an array.
internal static partial class DotNet
{
    private static bool IsList(SExprBase value) => value is List or LazySeq or ConsSequence or VectorValue or MapValue or SetValue;

    private static System.Collections.Generic.List<SExprBase> Items(SExprBase list)
    {
        var items = new System.Collections.Generic.List<SExprBase>();
        for (var rest = list switch { MapValue map => map.Entries(), SetValue set => set.Members(), _ => (ISequence)list }; rest.TryUncons(out var first, out var next); rest = next) items.Add(first);
        return items;
    }

    // The element type of the array to make for a parameter, or null if a list should be passed to it as it is.
    private static Type? ElementTypeFor(Type target) => IsFixed(target)
        ? ElementTypes.GetOrAdd(target, static t => FindElementType(t))
        : FindElementType(target);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Type?> ElementTypes = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (Type, ConstructorInfo)?> Collections = new();

    private static Type? FindElementType(Type target)
    {
        if (target == typeof(object)) return null;
        var element = target.IsSZArray ? target.GetElementType()!
            : !target.IsInterface ? null
            : target.IsGenericType ? target.GetGenericArguments()[0]
            : typeof(object);
        return element is null || typeof(SExprBase).IsAssignableFrom(element)
            || !target.IsAssignableFrom(element.MakeArrayType())
                ? null
                : element;
    }

    // The element type of a collection class, such as List<T> or HashSet<T>, that can be made from a list, along with
    // the constructor that makes it. Null for any other type.
    private static (Type Element, ConstructorInfo Constructor)? CollectionFor(Type target) => IsFixed(target)
        ? Collections.GetOrAdd(target, static t => FindCollection(t))
        : FindCollection(target);

    private static (Type Element, ConstructorInfo Constructor)? FindCollection(Type target)
    {
        if (!target.IsClass || target.IsAbstract || !target.IsGenericType) return null;
        foreach (var constructor in target.GetConstructors())
        {
            if (constructor.GetParameters() is not [{ ParameterType: { IsGenericType: true } source }]
                || source.GetGenericTypeDefinition() != typeof(IEnumerable<>)) continue;
            var element = source.GetGenericArguments()[0];
            if (typeof(IEnumerable<>).MakeGenericType(element).IsAssignableFrom(target))
                return (element, constructor);
        }

        return null;
    }

    private static bool TryConvertToCollection(
        SExprBase list, (Type Element, ConstructorInfo Constructor) collection, out Converted converted)
    {
        if (!TryConvertToArray(list, collection.Element, out converted)) return false;
        // After an array, or anything an array already is.
        var items = converted.Value;
        var type = collection.Constructor.DeclaringType!;
        converted = new(Guard($"new {NameOf(type)}", () => collection.Constructor.Invoke([items])), converted.Cost + 1);
        return true;
    }

    private static bool TryConvertToArray(SExprBase list, Type element, out Converted converted)
    {
        converted = default;
        var items = Items(list);
        var array = Array.CreateInstance(element, items.Count);
        var worst = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (!TryConvert(items[i], element, out var item)) return false;
            array.SetValue(item.Value, i);
            worst = Math.Max(worst, item.Cost);
        }

        // Closer than taking the list as an object, and closer the better its elements fit.
        converted = new(array, 18 + (worst + 9) / 10);
        return true;
    }

    // The array type that a list's elements suggest, for working out type arguments. Null if it has none.
    private static Type? ArrayTypeOf(SExprBase list)
    {
        var items = Items(list);
        var types = items.Select(i => Natural(i)?.GetType()).OfType<Type>().Distinct().ToList();
        // A nil is a null, which only an element type that allows null can hold.
        var hasNull = items.Any(i => Natural(i) is null);
        return types switch
        {
            [] => items.Count == 0 ? null : typeof(object[]),
            [var only] when !typeof(SExprBase).IsAssignableFrom(only) && !(hasNull && only.IsValueType) => only.MakeArrayType(),
            _ => typeof(object[])
        };
    }
}
