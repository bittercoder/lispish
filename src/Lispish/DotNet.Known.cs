using System.Reflection;

namespace Lispish;

// What a check can say of .Member where only the static type of its target is known. The types are all that a value of it
// may be at run time, so that only what every one of them refuses is refused. The imports are the namespaces whose
// extension methods a use may also be of.
internal static partial class DotNet
{
    internal enum MemberRefusal
    {
        Unknown,
        NotAMethod,
        ArgumentCount
    }

    // The .NET types that a value of a type can be, or null if a value may have members that the type does not say.
    internal static Type[]? ExactTypes(TypeExpr type)
    {
        if (TypeSubstitution.WithoutNil(type) is not NamedType { Arguments.Count: 0, Name: var name }) return null;
        switch (name)
        {
            case "String": return [typeof(string)];
            case "Integer": return [.. WholeTypes];
            case "Int32": return [typeof(int)];
            case "Int64": return [typeof(long)];
            case "Double": return [typeof(double)];
            case "Decimal": return [typeof(decimal)];
            case "Boolean": return [typeof(bool)];
            case "Char": return [typeof(char), typeof(System.Text.Rune)];
            case "DateTime": return [typeof(DateTime)];
            case "Guid": return [typeof(Guid)];
        }

        // Only the runtime's own types are sure to be loaded, and a subclass of an open one may have more.
        return name.StartsWith("System.", StringComparison.Ordinal) && TryFindType(name, out var found)
               && (found.IsSealed || found.IsValueType) && !found.IsEnum && !found.ContainsGenericParameters
               && !found.IsArray && !typeof(Delegate).IsAssignableFrom(found)
            ? [found]
            : null;
    }

    // Why a use of .name with a number of arguments after the target cannot be bound, or null if it may be.
    internal static MemberRefusal? Refuses(Type[] types, string name, int count, string[] imports)
    {
        if (name == "GetType" || Extensions(name, imports).Length > 0) return null;
        MemberRefusal? refusal = null;
        foreach (var type in types)
        {
            if (Refuses(type, name, count) is not { } why) return null;
            // A member that one of the types has says more than that another lacks it.
            if (refusal is null or MemberRefusal.Unknown) refusal = why;
        }

        return refusal;
    }

    private static MemberRefusal? Refuses(Type type, string name, int count)
    {
        var (value, isEvent, methods) = MemberNamed(type, name);
        if (value is not null) return count == 0 ? null : MemberRefusal.NotAMethod;
        // An event is refused in words of its own, and is what add! and remove! are given.
        if (isEvent) return null;
        if (methods.Length == 0) return MemberRefusal.Unknown;
        return methods.Any(m => Takes([.. m.GetParameters().Where(p => !IsOutOnly(p))], count))
            ? null
            : MemberRefusal.ArgumentCount;

        static bool Takes(ParameterInfo[] parameters, int given) => DotNetDeclarations.Takes(parameters, given);
    }

    // The argument types of each method of a name, as an error lists them.
    internal static IReadOnlyList<string> MethodSignatures(Type[] types, string name) => types
        .SelectMany(t => ProfileOf(t).Callable(name))
        .Select(Parameters)
        .Distinct()
        .Order(StringComparer.Ordinal)
        .ToList();

    // What .name gives, where every type has it and .NET says the same of each, in a type that Lispish has.
    internal static TypeExpr? MemberResult(Type[] types, string name, int count, string[] imports)
    {
        if (Extensions(name, imports).Length > 0) return null;
        TypeExpr? agreed = null;
        foreach (var type in types)
        {
            if (MemberResult(type, name, count) is not { } result || agreed is not null && !agreed.Equals(result)) return null;
            agreed = result;
        }

        return agreed;
    }

    // What Type.Member gives, for the links of a chain that follow it; null if that cannot be told.
    internal static TypeExpr? StaticValueResult(Type type, string name, int count) =>
        StaticMembers(type, name) switch
        {
            [PropertyInfo { GetMethod: { } get }] => count == 0 ? ResultType(get) ?? ExactResult(get.ReturnType) : null,
            _ => StaticResult(type, name, count)
        };

    // A struct, such as the DateTime of DateTime.Now, is just what it says, so its members can be checked.
    private static NamedType? ExactResult(Type type) =>
        type is { IsValueType: true, IsEnum: false, IsGenericType: false }
            ? new NamedType(BuiltInType.All.Values.FirstOrDefault(b => b.Carrier == type)?.Name ?? type.FullName!)
            : null;

    private static TypeExpr? MemberResult(Type type, string name, int count)
    {
        var (value, _, methods) = MemberNamed(type, name);
        if (value is not null)
            return count == 0 && value is PropertyInfo { GetMethod: { } get } ? ResultType(get) : null;
        var fitting = methods.OfType<MethodInfo>()
            .Where(m => !m.IsGenericMethod
                && DotNetDeclarations.Takes([.. m.GetParameters().Where(p => !IsOutOnly(p))], count))
            .ToArray();
        return AgreedResult(fitting);
    }
}
