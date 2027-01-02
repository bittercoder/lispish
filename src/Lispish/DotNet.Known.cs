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

    // Whether every method of the name that takes so many arguments refuses one of those given. A null is an argument
    // that nothing is known of, which any parameter may take. One that is not written is a specimen of its type. At is
    // the first argument that none of them takes, or -1.
    internal static bool NoneTakesGiven(
        Type[] types, string name, bool instance, IReadOnlyList<SExprBase?> given, IReadOnlyList<bool> written,
        out int at)
    {
        at = -1;
        var methods = types.SelectMany(type => MethodsNamed(type, name, instance))
            .Select(ProfileOf)
            .Where(profile => DotNetDeclarations.Takes(
                [.. profile.Parameters.Where(p => !IsOutOnly(p))], given.Count))
            .ToList();
        if (methods.Count == 0 || methods.Any(m => m.ContainsGenericParameters)) return false;
        var taken = new bool[given.Count];
        var anyFits = false;
        foreach (var method in methods)
        {
            var parameters = method.Parameters.Where(p => !IsOutOnly(p)).ToArray();
            var fits = true;
            for (var i = 0; i < given.Count; i++)
            {
                if (given[i] is not { } value || TakesAt(parameters, i, value, written[i])) taken[i] = true;
                else fits = false;
            }

            anyFits |= fits;
        }

        if (anyFits) return false;
        at = Array.IndexOf(taken, false);
        return true;

        static bool TakesAt(ParameterInfo[] parameters, int at, SExprBase value, bool written)
        {
            var parameter = parameters[Math.Min(at, parameters.Length - 1)];
            var target = parameter.ParameterType is { IsByRef: true } byRef
                ? byRef.GetElementType()!
                : parameter.ParameterType;
            // A conversion of the type's own may refuse the specimen and take the value that is there when it runs.
            return TryConvert(value, target, out _)
                || !written && ConversionsOf(target).Any(m => m.Name == "op_Implicit")
                || parameter.IsDefined(typeof(ParamArrayAttribute)) && TryConvert(value, target.GetElementType()!, out _);
        }
    }

    // A value that stands for any of a type in choosing a method, or null where one value cannot.
    internal static SExprBase? Specimen(TypeExpr type) => type is not NamedType { Arguments.Count: 0, Name: var name }
        ? null
        : name switch
        {
            "String" => new StringValue(""),
            "Integer" or "Int32" or "Int64" => new IntValue(0),
            "Double" => new DoubleValue(0),
            "Boolean" => BooleanValue.True,
            "Char" => new CharacterValue(new System.Text.Rune('a')),
            "Decimal" => new DotNetObject(0m),
            _ => null
        };

    private static IEnumerable<MethodBase> MethodsNamed(Type type, string name, bool instance) =>
        instance ? ProfileOf(type).Callable(name)
        : name == "new" ? type.GetConstructors()
        : StaticMembers(type, name).OfType<MethodInfo>();

    // The argument types of each method of a name, as an error lists them.
    internal static IReadOnlyList<string> MethodSignatures(Type[] types, string name, bool instance = true) => types
        .SelectMany(t => MethodsNamed(t, name, instance))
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

    // What .name gives where a subclass cannot change it: a property of one of .NET's own classes that is not
    // overridable. Such a class is open, so ExactTypes does not give it.
    internal static TypeExpr? FixedPropertyResult(TypeExpr type, string name) =>
        TypeSubstitution.WithoutNil(type) is NamedType { Arguments.Count: 0, Name: var written }
        && written.StartsWith("System.", StringComparison.Ordinal) && TryFindType(written, out var found)
        && found is { IsClass: true, ContainsGenericParameters: false }
        && MemberNamed(found, name).Value is PropertyInfo { GetMethod: { } get } && (!get.IsVirtual || get.IsFinal)
            ? ResultType(get)
            : null;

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
            ? new NamedType(BuiltInType.Holding(type) ?? type.FullName!)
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
