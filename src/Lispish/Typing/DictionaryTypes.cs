using System.Collections;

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
            (Argument(arguments[0]), Argument(arguments[1]) is NamedType { Name: "String" } text
                ? TypeSubstitution.Union(text, TypeExpr.Nil)
                : Argument(arguments[1])),
        _ => null
    };

    // Only a name that Lispish has a type for says anything.
    private static TypeExpr Argument(string name) => BuiltInType.Named(TypeSyntax.Canonical(name)) is { Name: var own }
        && own != "Object" ? new NamedType(own) : TypeExpr.Any;

    // Whether a value of the type is also a value of what is wanted, which is a .NET type or one of the language's.
    public static bool Is(NamedType wanted) => wanted.Name switch
    {
        "Seq" => wanted.Arguments.Count == 0,
        _ => wanted.Arguments.Count == 0 && TypeRules.Find(wanted.Name) is { IsInterface: true } found
             && found.IsAssignableFrom(typeof(Dictionary<object, object>))
    };

    // A dictionary that can change, whatever .NET class it is.
    public static bool IsHeld(SExprBase value, out IDictionary held)
    {
        held = value is DotNetObject { Value: IDictionary { IsReadOnly: false } found } ? found : null!;
        return held is not null;
    }

    public static IEnumerable<(SExprBase Key, SExprBase Value)> Entries(IDictionary held)
    {
        foreach (DictionaryEntry entry in held) yield return (DotNet.ToLispish(entry.Key), DotNet.ToLispish(entry.Value));
    }

    // Whether .NET's own types of the keys and values already keep them to what is wanted, so that none need looking at.
    public static bool Guarantees(IDictionary held, TypeExpr key, TypeExpr value) =>
        held.GetType() is { IsGenericType: true } type && type.GetGenericArguments() is [var keys, var values]
        // A key is never nil.
        && (Keeps(keys, key) || keys == typeof(string) && key is NamedType { Name: "String", Arguments.Count: 0 })
        && Keeps(values, value);

    private static bool Keeps(Type held, TypeExpr wanted) => wanted.Equals(TypeExpr.Any)
        || wanted is NamedType { Arguments.Count: 0, Name: var name } && held.IsValueType
        && (name == "Integer" ? held == typeof(long) || held == typeof(int) : BuiltInType.Converted(name) == held);
}
