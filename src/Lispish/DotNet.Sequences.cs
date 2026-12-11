namespace Lispish;

// A list or lazy sequence given to a parameter that takes a collection is converted element by element, to an array.
internal static partial class DotNet
{
    private static bool IsList(SExprBase value) => value is List or LazySeq or ConsSequence;

    private static System.Collections.Generic.List<SExprBase> Items(SExprBase list)
    {
        var items = new System.Collections.Generic.List<SExprBase>();
        for (var rest = (ISequence)list; rest.TryUncons(out var first, out var next); rest = next) items.Add(first);
        return items;
    }

    // The element type of the array to make for a parameter, or null if a list should be passed to it as it is.
    private static Type? ElementTypeFor(Type target)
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
        var types = Items(list).Select(i => Natural(i)?.GetType()).OfType<Type>().Distinct().ToList();
        return types switch
        {
            [] => null,
            [var only] when !typeof(SExprBase).IsAssignableFrom(only) => only.MakeArrayType(),
            _ => typeof(object[])
        };
    }
}
