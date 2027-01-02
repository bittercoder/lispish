using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Lispish;

// What the LispishType attributes of a C# member say of its arguments and result, which its .NET types do not.
internal static partial class DotNet
{
    // The types in step with the parameters; null where neither a parameter nor the result declares one.
    private sealed record MemberTypes(TypeExpr?[] Parameters, TypeExpr? Result);

    private static readonly ConditionalWeakTable<MethodBase, MemberTypes?> DeclaredMembers = new();

    private static MemberTypes? TypesDeclaredOn(MethodBase method) => DeclaredMembers.GetValue(method, static method =>
    {
        // The classes that Lispish makes are checked by what makes them.
        if (method.Module.Assembly.IsDynamic) return null;
        var parameters = method.GetParameters().Select(p => DeclaredOn(p, p.ParameterType)).ToArray();
        // What a task gives is not there to check when the call returns it.
        var result = method is MethodInfo { ReturnParameter: var returns } && returns.ParameterType != typeof(void)
            && !IsTask(returns.ParameterType)
                ? DeclaredOn(returns, returns.ParameterType)
                : null;
        return result is null && parameters.All(p => p is null) ? null : new(parameters, result);
    });

    private static bool IsTask(Type type) =>
        typeof(Task).IsAssignableFrom(type) || type == typeof(ValueTask)
        || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>);

    private static TypeExpr? DeclaredOn(ICustomAttributeProvider member, Type carrier)
    {
        if (!member.IsDefined(typeof(LispishTypeAttribute), inherit: false)) return null;
        var (type, problem) = TypeSchema.OfMember(member, carrier);
        if (problem is null) return type;
        Console.Error.WriteLine("Warning: " + problem);
        return null;
    }

    private static void CheckArguments(Candidate chosen, IReadOnlyList<SExprBase> args, int skipped, string name)
    {
        if (TypesDeclaredOn(chosen.Method) is not { } declared) return;
        var parameters = chosen.Profile.Parameters;
        var next = skipped;
        for (var i = 0; i < parameters.Length; i++)
        {
            if (chosen.Profile.OutOnly[i]) continue;
            var gathered = chosen.Expanded && i == parameters.Length - 1;
            if (!gathered && next >= args.Count) break;
            var at = next++;
            if (declared.Parameters[i] is not { } type) continue;
            var value = gathered ? ToLispish(chosen.Arguments[i])
                : args[at] is TypedValue typed ? ToLispish(typed.Value)
                : args[at];
            if (IsOfDeclared(value, type)) continue;
            var shown = gathered ? BindingList.Build([.. args.Skip(at)], default) : value;
            var message = $"{name}: {parameters[i].Name} must be {type}, but was given "
                + $"{Blame.ShownWithin(shown, 60)}, {(gathered ? "the rest of the arguments" : Blame.Describe(value))}";
            var hint = $"Give {parameters[i].Name} a value that fits the type that {name} declares for it.";
            throw gathered
                ? new EvalException(message, default)
                {
                    Explain = _ => new Diagnostic("Wrong type")
                    {
                        Primary = new Label(default, $"{parameters[i].Name} is given {Blame.ShownWithin(shown, 60)}"),
                        Expected = type.ToString(),
                        Hint = hint
                    }
                }
                : EvalException.Blaming(message, new Blame(at, name, type.ToString(), value) { Hint = hint });
        }
    }

    private static SExprBase CheckResult(MethodBase method, SExprBase result, string name)
    {
        if (TypesDeclaredOn(method)?.Result is not { } type || IsOfDeclared(result, type)) return result;
        var (shown, kind) = (Blame.ShownWithin(result, 60), Blame.Describe(result));
        throw new EvalException($"{name}: the result must be {type}, but is {shown}, {kind}", default)
        {
            Explain = _ => new Diagnostic("Wrong result")
            {
                Primary = new Label(default, $"this call of {name} gives {kind}"),
                ExpectedIntro = $"{name} declares that it returns:",
                Expected = type.ToString(),
                ActualIntro = "But it gave:",
                Actual = shown,
                Hint = "The method is C#'s: correct what it returns, or its LispishType attribute."
            }
        };
    }

    // A value is held to what .NET cannot say of it: the items of a collection, whatever .NET has it as. What is only a
    // sequence is not run to see what is in it.
    private static bool IsOfDeclared(SExprBase value, TypeExpr type) => (value, type) switch
    {
        (_, BoundedType bounded) => IsOfDeclared(value, bounded.Type) && Admit.AcceptsOwn(value, bounded, null),
        (_, WhereType where) => IsOfDeclared(value, where.Type),
        (NilValue, _) => Admit.Accepts(value, type),
        (_, UnionType union) => union.Choices.Any(c => IsOfDeclared(value, c)),
        (DotNetObject { Value: IDictionary entries }, NamedType { Name: "Map", Arguments: [var key, var held] }) =>
            entries.Keys.Cast<object>().All(k => IsOfDeclared(ToLispish(k), key) && IsOfDeclared(ToLispish(entries[k]), held)),
        (DotNetObject { Value: IEnumerable items and not IDictionary },
                NamedType { Name: "List" or "Vector" or "Set" or "Seq" or "Array", Arguments: [var item] }) =>
            !TypeRules.IsCollection(items) || items.Cast<object?>().All(i => IsOfDeclared(ToLispish(i), item)),
        // .NET makes an array of any of these.
        (List or VectorValue or SetValue, NamedType { Name: "Array", Arguments: [var item] }) =>
            TypeRules.Items(value)!.All(i => IsOfDeclared(i, item)),
        // A .NET object that stands for a declared type is as much as .NET says.
        (DotNetObject, DeclaredType) => true,
        _ => Admit.Accepts(value, type)
    };

    // What every static method of the name that takes so many arguments is said by .NET to give, where that is a value
    // that Lispish has a type for.
    internal static TypeExpr? StaticResult(Type type, string member, int count)
    {
        var fitting = StaticMembers(type, member).OfType<MethodInfo>()
            .Where(m => !m.IsGenericMethod
                && DotNetDeclarations.Takes([.. m.GetParameters().Where(p => !IsOutOnly(p))], count))
            .ToArray();
        return AgreedResult(fitting);
    }

    private static TypeExpr? AgreedResult(MethodInfo[] fitting)
    {
        // What is passed by reference is given back beside the result.
        if (fitting.Any(m => m.GetParameters().Any(p => p.ParameterType.IsByRef && !p.IsIn))) return null;
        if (fitting.Length > 0 && fitting.All(m => m.ReturnType == typeof(void))) return TypeExpr.Nil;
        var results = fitting.Select(ResultType).Distinct().ToArray();
        return results is [var one] ? one : null;
    }

    // The name that Lispish has for the values of a number, a string, a character or a Boolean of .NET's.
    private static string? ScalarName(Type type) => Type.GetTypeCode(type) switch
    {
        _ when type.IsEnum => null,
        TypeCode.Boolean => "Boolean",
        TypeCode.Int16 or TypeCode.Int32 or TypeCode.Int64 => "Integer",
        TypeCode.Double => "Double",
        TypeCode.Decimal => "Decimal",
        TypeCode.Char => "Char",
        TypeCode.String => "String",
        _ => type == typeof(System.Numerics.BigInteger) ? "Integer" : null
    };

    private static TypeExpr? ResultType(MethodInfo method)
    {
        var returned = method.ReturnType;
        var valued = Nullable.GetUnderlyingType(returned);
        var result = ScalarName(valued ?? returned) is { } name ? new NamedType(name) : ItemsType(returned);
        if (result is null) return null;
        var nullable = valued is not null || !returned.IsValueType && !GivesValue(method);
        return nullable ? TypeSubstitution.Union(result, TypeExpr.Nil) : result;
    }

    // An array, or a sequence or collection of .NET's, of values that Lispish has a type for.
    private static TypeExpr? ItemsType(Type type)
    {
        var (kind, item) = type.IsSZArray ? ("Array", type.GetElementType()!)
            : ItemOf(type) is { } walked ? ("Seq", walked)
                : (null, null);
        return item is not null && ScalarName(item) is { } name ? new NamedType(kind!, new NamedType(name)) : null;
    }

    // What walking a value of a type gives, where .NET says it once.
    private static Type? ItemOf(Type type)
    {
        var walked = type.GetInterfaces().Append(type)
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            .ToArray();
        return walked is [var one] ? one.GetGenericArguments()[0] : null;
    }

    /// <summary>
    /// The signature that the attributes of the public members of a name declare for a call of a number of arguments, or
    /// null where they declare nothing. A type is given where every overload that may be picked declares the same.
    /// </summary>
    internal static CallSignature? DeclaredSignature(Type type, string member, bool instance, int count, string name)
    {
        MethodBase[] methods = member == "new"
            ? type.GetConstructors()
            : [.. type.GetMethods(BindingFlags.Public | BindingFlags.FlattenHierarchy
                | (instance ? BindingFlags.Instance : BindingFlags.Static)).Where(m => m.Name == member)];
        var fitting = methods
            .Where(m => DotNetDeclarations.Takes([.. m.GetParameters().Where(p => !IsOutOnly(p))], count)).ToArray();
        var declared = fitting.Select(TypesDeclaredOn).ToArray();
        // An out parameter takes no argument, so which parameter an argument is for is not told by its place.
        if (declared.Length == 0 || declared.Any(d => d is null) || fitting.Any(m => m.GetParameters().Any(IsOutOnly)))
            return null;

        static TypeExpr? Agreed(IEnumerable<TypeExpr?> types) =>
            types.Distinct().ToArray() is [var one] ? one : null;

        // A list or vector can be given where an array is declared, which only the call itself allows for.
        static TypeExpr? Judged(TypeExpr? type) => type is NamedType { Name: "Array" } ? null : type;

        // The names are those of the first, which errors show.
        var names = fitting[0].GetParameters();
        var parameters = Enumerable.Range(0, count).Select(i =>
            (Parameter)(i < names.Length ? names[i].Name! : $"arg{i}") with
            {
                Type = Judged(Agreed(fitting.Select((m, at) => i < m.GetParameters().Length && !IsGathering(m.GetParameters()[i])
                    ? declared[at]!.Parameters[i]
                    : null)))
            });
        return new CallSignature(name, parameters)
        {
            Result = Agreed(declared.Select(d => d!.Result))
        };

        static bool IsGathering(ParameterInfo parameter) => parameter.IsDefined(typeof(ParamArrayAttribute));
    }
}
