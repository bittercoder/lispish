using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Reflection;

namespace Lispish;

// The collections of .NET's own that can be read without running a program's code, and that come to an end. Any other
// IEnumerable may do neither.
internal static class DotNetCollections
{
    private static readonly HashSet<Type> Known =
    [
        typeof(Dictionary<,>), typeof(SortedDictionary<,>), typeof(SortedList<,>), typeof(OrderedDictionary<,>),
        typeof(ConcurrentDictionary<,>), typeof(ImmutableDictionary<,>), typeof(ImmutableSortedDictionary<,>),
        typeof(Hashtable), typeof(SortedList),
        typeof(List<>), typeof(LinkedList<>), typeof(Queue<>), typeof(Stack<>), typeof(ConcurrentQueue<>),
        typeof(ConcurrentStack<>), typeof(ConcurrentBag<>), typeof(ImmutableArray<>), typeof(ImmutableList<>),
        typeof(ImmutableQueue<>), typeof(ImmutableStack<>), typeof(ArrayList), typeof(Queue), typeof(Stack),
        typeof(HashSet<>), typeof(SortedSet<>), typeof(ImmutableHashSet<>), typeof(ImmutableSortedSet<>),
    ];

    // Each of these reads whatever it was given, which it keeps in a protected property.
    private static readonly Dictionary<Type, string> Wrappers = new()
    {
        [typeof(ReadOnlyCollection<>)] = "Items",
        [typeof(Collection<>)] = "Items",
        [typeof(ObservableCollection<>)] = "Items",
        [typeof(ReadOnlyDictionary<,>)] = "Dictionary",
    };

    public static bool ReadRunsNoCode(object value)
    {
        var type = value.GetType();
        if (type.IsArray) return true;

        var definition = Definition(type);
        if (Wrappers.TryGetValue(definition, out var property))
            return ReadRunsNoCode(type.GetProperty(property, BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(value)!);

        return Known.Contains(definition) || IsFrozen(type, typeof(FrozenSet<>)) || IsFrozen(type, typeof(FrozenDictionary<,>));
    }

    public static bool IsSet(Type type) =>
        Definition(type) is var definition && (definition == typeof(HashSet<>) || definition == typeof(ImmutableHashSet<>)
            || IsSortedSet(definition) || IsFrozen(type, typeof(FrozenSet<>)));

    public static bool IsSorted(Type type) =>
        Definition(type) is var definition && (IsSortedSet(definition) || definition == typeof(SortedDictionary<,>)
            || definition == typeof(SortedList<,>) || definition == typeof(ImmutableSortedDictionary<,>)
            || definition == typeof(SortedList));

    private static bool IsSortedSet(Type definition) =>
        definition == typeof(SortedSet<>) || definition == typeof(ImmutableSortedSet<>);

    private static Type Definition(Type type) => type.IsGenericType ? type.GetGenericTypeDefinition() : type;

    // What makes a frozen collection returns one of many classes of .NET's own that derive from the named type.
    private static bool IsFrozen(Type type, Type frozen)
    {
        for (var of = type; of is not null && of.Assembly == frozen.Assembly; of = of.BaseType)
            if (Definition(of) == frozen) return true;

        return false;
    }
}
