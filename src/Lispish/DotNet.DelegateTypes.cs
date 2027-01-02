using System.Numerics;
using System.Reflection;

namespace Lispish;

// What a check can say of a function given to a .NET member that takes a delegate.
internal static partial class DotNet
{
    // The function that an argument of a member is, where every overload that the run may pick agrees. Any stands for
    // what they disagree on or what Lispish has no type for. The arity is how many arguments the function takes.
    internal static (string Name, FunctionType Function)? DelegateTaken(Type type, string member, bool instance, int count,
        int argument, (int Least, int Most)? arity, string[]? imports, TypeExpr? item = null)
    {
        MethodBase[] own = member == "new"
            ? type.GetConstructors()
            : [.. type.GetMethods(BindingFlags.Public | (instance ? BindingFlags.Instance : BindingFlags.Static | BindingFlags.FlattenHierarchy))
                .Where(m => m.Name == member)];
        var taken = own
            .Select(m => (Parameters: m.GetParameters().Where(p => !IsOutOnly(p)).ToArray(), Bound: (Dictionary<Type, Type>?)null))
            .Where(m => DotNetDeclarations.Takes(m.Parameters, count))
            .ToList();
        var found = Functions(taken, argument, arity, item);

        // As at run time, extension methods are for what no method of the type's own can take. Where the imports are not
        // known, neither is which of them the run picks.
        if (found.Count == 0 && instance && imports is not null)
            found = Functions(
                [
                    .. Extensions(member, imports).OfType<MethodInfo>()
                        .Select(m => (Method: m, Parameters: m.GetParameters()))
                        .Where(m => DotNetDeclarations.Takes(m.Parameters, count + 1))
                        .Select(m => (m.Parameters, Bound: Bind(m.Parameters[0].ParameterType, type)))
                        .Where(m => m.Bound is not null)
                        .Select(m => (Parameters: m.Parameters[1..], m.Bound))
                ], argument, arity, item);

        if (found.Count == 0 || found.Any(f => f.Function is null)) return null;
        var functions = found.Select(f => f.Function!).ToList();
        if (functions.Select(f => f.Parameters.Count).Distinct().Count() != 1) return null;
        var parameters = Enumerable.Range(0, functions[0].Parameters.Count)
            .Select(i => Agreed(functions.Select(f => f.Parameters[i]))).ToArray();
        return (found[0].Name, new FunctionType(parameters, Agreed(functions.Select(f => f.Result))));

        static TypeExpr Agreed(IEnumerable<TypeExpr> types) =>
            types.Distinct().ToArray() is [var one] ? one : TypeExpr.Any;
    }

    // What each overload that a function could be given to takes there; a null function is one that takes it as it is.
    private static System.Collections.Generic.List<(string Name, FunctionType? Function)> Functions(
        System.Collections.Generic.List<(ParameterInfo[] Parameters, Dictionary<Type, Type>? Bound)> overloads,
        int argument, (int Least, int Most)? arity, TypeExpr? item)
    {
        var found = new System.Collections.Generic.List<(string, FunctionType?)>();
        foreach (var (parameters, bound) in overloads)
        {
            if (argument >= parameters.Length) continue;
            var parameter = parameters[argument];
            if (parameter.ParameterType.IsAssignableFrom(typeof(ClosureValue)) || parameter.ParameterType.IsGenericParameter
                || parameter.IsDefined(typeof(ParamArrayAttribute)))
                found.Add((parameter.Name!, null));
            else if (DelegateShape(parameter.ParameterType, bound, item) is { } function
                     && (arity is not var (least, most) || function.Parameters.Count >= least && function.Parameters.Count <= most))
                found.Add((parameter.Name!, function));
        }

        return found;
    }

    // The function that a delegate type takes, or null where it is not one that a function can be given to.
    internal static FunctionType? DelegateShape(Type type, Dictionary<Type, Type>? bound = null, TypeExpr? item = null)
    {
        if (!typeof(Delegate).IsAssignableFrom(type) || type.IsAbstract) return null;
        // An open delegate of a generic method is read from its definition, and then closed by what is bound.
        var open = type.ContainsGenericParameters && type.IsGenericType;
        var signature = (open ? type.GetGenericTypeDefinition() : type).GetMethod("Invoke");
        if (signature is null || signature.GetParameters().Any(p => p.ParameterType.IsByRef || p.ParameterType.IsByRefLike))
            return null;

        // The type that stands in a place of the signature, or null where it is not settled.
        Type? Closed(Type said)
        {
            if (open && said.IsGenericTypeParameter) said = type.GetGenericArguments()[said.GenericParameterPosition];
            if (said.IsGenericMethodParameter) return bound?.GetValueOrDefault(said);
            return said.ContainsGenericParameters ? null : said;
        }

        TypeExpr Said(Type said) => Closed(said) is not { } closed ? TypeExpr.Any
            : closed == typeof(Item) ? item!
            : PassedType(closed);

        var result = Closed(signature.ReturnType);
        // What a function returns is converted by a type's implicit operators, whose sources are not all listed here.
        var given = result is null || result == typeof(void) || ConvertsImplicitly(result) ? TypeExpr.Any : Said(signature.ReturnType);
        // A reference that the function gives may be nil.
        if (result is { IsValueType: false } && result != typeof(Item) && given != TypeExpr.Any)
            given = TypeSubstitution.Union(given, TypeExpr.Nil);
        // A number is converted to a wider one on the way back.
        if (given is NamedType { Name: "Double" or "Single" or "Decimal" })
            given = TypeSubstitution.Union(given, new NamedType("Integer"));
        return new FunctionType([.. signature.GetParameters().Select(p => Said(p.ParameterType))], given);
    }

    private static bool ConvertsImplicitly(Type type) =>
        type != typeof(decimal) && type.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Any(m => m.Name == "op_Implicit" && m.ReturnType == type);

    // The type in Lispish of a value that .NET passes as a type, or Any where that says too little of it.
    private static TypeExpr PassedType(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } valued)
            return PassedType(valued) is var held && held == TypeExpr.Any ? held : TypeSubstitution.Union(held, TypeExpr.Nil);
        if (type == typeof(BigInteger)) return new NamedType("Integer");
        var name = type.IsEnum ? null : Type.GetTypeCode(type) switch
        {
            TypeCode.Boolean => "Boolean",
            TypeCode.Int16 or TypeCode.Int32 or TypeCode.Int64 => "Integer",
            TypeCode.Double => "Double",
            TypeCode.Decimal => "Decimal",
            TypeCode.Char => "Char",
            TypeCode.String => "String",
            TypeCode.DateTime => "DateTime",
            _ => type == typeof(Guid) ? "Guid" : null
        };
        if (name is not null) return new NamedType(name);
        // A collection or an interface may reach the function as a value of Lispish's, and a program's own class is not
        // known by .NET's name for it.
        return type is { IsClass: true } or { IsValueType: true, IsPrimitive: false, IsEnum: false }
               && type != typeof(object) && !type.IsArray && !type.IsGenericType && !type.Module.Assembly.IsDynamic
               && type.Assembly != typeof(SExprBase).Assembly && type.FullName?.StartsWith("System.", StringComparison.Ordinal) == true
               && !typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && !typeof(Delegate).IsAssignableFrom(type)
               && !typeof(Task).IsAssignableFrom(type)
            ? new NamedType(type.FullName)
            : TypeExpr.Any;
    }

    // Stands for an item of a collection of Lispish's, whose type .NET has none for.
    internal sealed class Item;

    // What the type parameters of an extension method are, given the target that its first parameter takes; null where
    // it does not take the target.
    private static Dictionary<Type, Type>? Bind(Type wanted, Type given)
    {
        var bound = new Dictionary<Type, Type>();
        return Matches(wanted, given) ? bound : null;

        bool Matches(Type pattern, Type type)
        {
            if (pattern.IsGenericParameter)
                return bound.TryGetValue(pattern, out var held) ? held == type : bound.TryAdd(pattern, type);
            if (!pattern.ContainsGenericParameters) return pattern.IsAssignableFrom(type);
            if (pattern.IsArray) return type.IsArray && Matches(pattern.GetElementType()!, type.GetElementType()!);
            if (!pattern.IsGenericType) return false;
            var definition = pattern.GetGenericTypeDefinition();
            var match = type.GetInterfaces().Prepend(type).Concat(BaseTypes(type))
                .FirstOrDefault(t => t.IsGenericType && t.GetGenericTypeDefinition() == definition);
            return match is not null && pattern.GetGenericArguments().Zip(match.GetGenericArguments()).All(p => Matches(p.First, p.Second));
        }

        static IEnumerable<Type> BaseTypes(Type type)
        {
            for (var of = type.BaseType; of is not null; of = of.BaseType) yield return of;
        }
    }
}
