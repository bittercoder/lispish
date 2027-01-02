using System.Collections;
using System.Numerics;
using System.Reflection;

namespace Lispish;

// What the type of a mutable dictionary says of its keys and values: (MutableDictionary K V), or .NET's own name for one.
internal static class DictionaryTypes
{
    public const string Name = "MutableDictionary";

    // The key and value types, or null where the type is not of a dictionary, or does not say.
    public static (TypeExpr Key, TypeExpr Value)? Of(TypeExpr type) => TypeSubstitution.WithoutNil(type) switch
    {
        NamedType { Name: Name, Arguments: [var key, var value] } => (key, value),
        // .NET holds a nil where its type of the values is a class, as it is of a string.
        NamedType { Arguments.Count: 0, Name: var written } when TypeNames.TrySplitGeneric(written, out var open, out var arguments)
            && open is "System.Collections.Generic.Dictionary<,>" or "System.Collections.Concurrent.ConcurrentDictionary<,>" =>
            (Argument(arguments[0]), OrNil(Argument(arguments[1]))),
        _ => null
    };

    // A MutableDictionary may hold any object, and then keeps the number as it is given.
    public static bool Widens(TypeExpr dictionary, TypeExpr held, SExprBase given, TypeExpr? known) =>
        TypeSubstitution.WithoutNil(dictionary) is NamedType { Name: not Name }
        && DotNet.WidensNumber(given, known, TypeRules.Carry(held).Carrier);

    // The item type of a .NET List, or null where the type is not of one, or does not say.
    public static TypeExpr? ItemOfList(TypeExpr type) =>
        TypeSubstitution.WithoutNil(type) is NamedType { Arguments.Count: 0, Name: var written }
        && TypeNames.TrySplitGeneric(written, out var open, out var arguments)
        && open == "System.Collections.Generic.List<>" && Argument(arguments[0]) is var item && !item.Equals(TypeExpr.Any)
            ? OrNil(item)
            : null;

    private static TypeExpr OrNil(TypeExpr value) =>
        value is NamedType { Name: "String" } ? TypeSubstitution.Union(value, TypeExpr.Nil) : value;

    // Only a name that Lispish has a type for says anything.
    private static TypeExpr Argument(string name) =>
        (BuiltInType.Named(TypeSyntax.Canonical(name))?.Name
            // A dictionary that new made is named with .NET's own names, such as System.Int32.
            ?? (DotNet.TryFindArgument(name, out var type) ? BuiltInType.Holding(type) : null))
        is { } own && own != "Object" ? new NamedType(own) : TypeExpr.Any;

    // For each argument of a member of a .NET dictionary, its name, whether it is a key or a value, and the .NET type
    // that holds it, where every overload that takes this many declares it a key, or every one a value; null elsewhere.
    // An extension method's first parameter is the dictionary.
    public static (string Name, bool Key, Type Held)?[] Arguments(IEnumerable<MethodBase> methods, int count)
    {
        static ParameterInfo[] Taken(MethodBase method) =>
            [.. method.GetParameters().Skip(method.IsStatic ? 1 : 0).Where(p => !DotNet.IsOutOnly(p))];

        var overloads = methods.Select(m => (Made: Taken(m), Declared: Open(m)))
            .Where(m => m.Declared is not null && m.Made.Length == count)
            .Select(m => (m.Made, Declared: Taken(m.Declared!))).ToList();
        return Enumerable.Range(0, count)
            .Select(i => overloads.Select(m => IsKey(m.Declared[i].ParameterType)).Distinct().ToArray() is [{ } key]
                ? (overloads[0].Declared[i].Name!, key, overloads[0].Made[i].ParameterType)
                : ((string, bool, Type)?)null)
            .ToArray();
    }

    // What an error says a dictionary's key or value has to be.
    public static string Wanted(bool key, Type held) =>
        $"a {(key ? "key" : "value")} of type {BuiltInType.Holding(held) ?? Blame.TypeName(held)}";

    // The method as its generic definition declares it, which says TKey where a made one says String.
    private static MethodBase? Open(MethodBase method) => method.IsStatic
        ? method is MethodInfo { IsGenericMethod: true } made ? made.GetGenericMethodDefinition() : method
        : method.DeclaringType is { IsGenericType: true } type && type.GetInterfaces().Prepend(type).Any(IsDictionary)
            ? (MethodBase)type.GetGenericTypeDefinition().GetMemberWithSameMetadataDefinitionAs(method)
            : null;

    private static bool IsDictionary(Type type) => type.IsGenericType
        && (type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)
            || type.GetGenericTypeDefinition() == typeof(IDictionary<,>));

    private static bool? IsKey(Type parameter) => !parameter.IsGenericParameter ? null : parameter.Name switch
    {
        "TKey" => true,
        "TValue" => false,
        _ => null
    };

    // Whether a value of the type is also a value of what is wanted, which is a .NET type or one of the language's.
    public static bool Is(NamedType wanted) => wanted.Arguments.Count == 0
        && (wanted.Name == "Seq" || TypeRules.Find(wanted.Name) is { IsInterface: true } found
            && found.IsAssignableFrom(typeof(Dictionary<object, object>)));

    // A dictionary that can change, whatever .NET class it is.
    public static bool IsHeld(SExprBase value, out IDictionary held)
    {
        held = value is DotNetObject { Value: IDictionary { IsReadOnly: false } found } ? found : null!;
        return held is not null;
    }

    public static IEnumerable<(SExprBase Key, SExprBase Value)> Entries(IDictionary held) =>
        DotNetCollections.Entries(held).Select(e => (DotNet.ToLispish(e.Key), DotNet.ToLispish(e.Value)));

    // Whether .NET's own types of the keys, and of the values, already keep them to what is wanted, so that those need no
    // looking at.
    public static (bool Keys, bool Values) Guaranteed(IDictionary held, TypeExpr key, TypeExpr value) =>
        held.GetType() is { IsGenericType: true } type && type.GetGenericArguments() is [var keys, var values]
            // A key is never nil, and a value that is a string may be.
            ? (Keeps(keys, key) || keys == typeof(string) && IsString(key),
                Keeps(values, value) || values == typeof(string) && value is UnionType union
                    && union.Choices.Contains(TypeExpr.Nil) && IsString(TypeSubstitution.WithoutNil(union)))
            : (key.Equals(TypeExpr.Any), value.Equals(TypeExpr.Any));

    // Whether .NET's types of the keys and of the values are the ones declared.
    public static bool Matches(IDictionary held, TypeExpr key, TypeExpr value)
    {
        // A class of .NET's may derive from Dictionary<K,V> without being generic itself.
        var type = held.GetType();
        var arguments = type.GetInterfaces().FirstOrDefault(i =>
            i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>))?.GetGenericArguments() ?? [];
        return arguments is [var keys, var values]
            ? IsExactly(keys, key) && IsExactly(values, value)
            : !KeptType.Asks(key) && !KeptType.Asks(value);
    }

    private static bool IsExactly(Type held, TypeExpr wanted) =>
        !KeptType.Asks(wanted) || TypeSubstitution.WithoutNil(wanted) switch
        {
            NamedType { Name: "Integer" } => held == typeof(long) || held == typeof(int) || held == typeof(BigInteger),
            NamedType { Name: Name, Arguments: [var key, var value] } => held.IsGenericType
                && held.GetGenericArguments() is [var keys, var values] && IsExactly(keys, key) && IsExactly(values, value),
            NamedType { Arguments.Count: 0, Name: var name } => BuiltInType.Converted(name) == held
                || TypeRules.Find(name) == held || DotNet.NameOf(held) == name,
            _ => false
        };

    private static bool IsString(TypeExpr type) => type is NamedType { Name: "String", Arguments.Count: 0 };

    private static bool Keeps(Type held, TypeExpr wanted) => wanted.Equals(TypeExpr.Any)
        || wanted is NamedType { Arguments.Count: 0, Name: var name } && held.IsValueType
        && (name == "Integer" ? held == typeof(long) || held == typeof(int) : BuiltInType.Converted(name) == held);

    // The types written first in a call of mutable-dict, or null where it starts with an entry or has nothing.
    public static (Symbol Key, Symbol Value)? Written(IReadOnlyList<SExprBase> parts) =>
        parts.Count > 1 && parts[1] is List { Count: 2 } pair && pair[0] is Symbol key && pair[1] is Symbol value
            ? (key, value)
            : null;
}
