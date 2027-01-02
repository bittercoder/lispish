using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;

namespace Lispish;

// Reflection can't pass or return a span, which only lives on the stack. A method that uses one is called through
// code compiled for it, which takes arrays and makes the spans itself.
internal static partial class DotNet
{
    private static readonly ConcurrentDictionary<MethodBase, Func<object?, object?[], object?>> Stubs = new();

    internal static bool IsSpan(Type type) => type.IsGenericType
        && type.GetGenericTypeDefinition() is var definition
        && (definition == typeof(Span<>) || definition == typeof(ReadOnlySpan<>));

    // The array that a value gives a span parameter. A string gives characters to read, but not to write.
    private static bool TryConvertToSpan(SExprBase value, Type span, out Converted converted)
    {
        const int Cost = 25; // after anything that takes the value as it is, before taking it as an object
        var array = span.GetGenericArguments()[0].MakeArrayType();
        converted = Natural(value) switch
        {
            null => new(null, Cost + 15), // an empty span, if nothing takes nil itself
            string s when span == typeof(ReadOnlySpan<char>) => new(s.ToCharArray(), Cost),
            { } natural when natural.GetType() == array => new(natural, Cost),
            _ => default
        };
        return converted.Cost > 0;
    }

    private static Func<object?, object?[], object?> Compile(MethodBase method)
    {
        var receiver = Expression.Parameter(typeof(object));
        var args = Expression.Parameter(typeof(object[]));
        var locals = new System.Collections.Generic.List<ParameterExpression>();
        var before = new System.Collections.Generic.List<Expression>();
        var after = new System.Collections.Generic.List<Expression>();

        var passed = method.GetParameters().Select(parameter =>
        {
            Expression slot = Expression.ArrayAccess(args, Expression.Constant(parameter.Position));
            var type = parameter.ParameterType;
            if (IsSpan(type))
            {
                var array = type.GetGenericArguments()[0].MakeArrayType();
                return Expression.Convert(
                    Expression.Convert(slot, array), type, type.GetMethod("op_Implicit", [array]));
            }

            // A null value type is one left to its default, which reflection reports as null for many structs.
            if (!type.IsByRef)
                return type.IsValueType && Nullable.GetUnderlyingType(type) is null
                    ? Expression.Condition(Expression.Equal(slot, Expression.Constant(null)),
                        Expression.Default(type), Expression.Convert(slot, type))
                    : (Expression)Expression.Convert(slot, type);

            // An out or ref one is passed in a local, and copied back afterwards.
            var local = Expression.Variable(type.GetElementType()!);
            locals.Add(local);
            before.Add(Expression.Assign(local, Expression.Condition(
                Expression.Equal(slot, Expression.Constant(null)),
                Expression.Default(local.Type),
                Expression.Convert(slot, local.Type))));
            after.Add(Expression.Assign(slot, Expression.Convert(local, typeof(object))));
            return (Expression)local;
        }).ToArray();

        var call = method switch
        {
            ConstructorInfo constructor => Expression.New(constructor, passed),
            MethodInfo { IsStatic: true } function => Expression.Call(function, passed),
            _ => (Expression)Expression.Call(
                method.DeclaringType!.IsValueType
                    ? Expression.Unbox(receiver, method.DeclaringType)
                    : Expression.Convert(receiver, method.DeclaringType),
                (MethodInfo)method, passed)
        };

        // A span of characters comes back as a string, and any other as an array.
        if (IsSpan(call.Type))
        {
            call = call.Type == typeof(ReadOnlySpan<char>)
                ? Expression.Call(call, nameof(ToString), null)
                : Expression.Call(call, "ToArray", null);
        }

        var result = Expression.Variable(typeof(object));
        locals.Add(result);
        before.Add(call.Type == typeof(void)
            ? call
            : Expression.Assign(result, Expression.Convert(call, typeof(object))));
        var body = Expression.Block(locals, [.. before, .. after, result]);
        return Expression.Lambda<Func<object?, object?[], object?>>(body, receiver, args).Compile();
    }

    private static object? InvokeStub(MethodBase method, object? receiver, object?[] arguments, string name)
    {
        // Compiled code has no notion of an argument left to its default.
        var parameters = ProfileOf(method).Parameters;
        for (var i = 0; i < arguments.Length; i++)
            if (arguments[i] == Type.Missing)
                arguments[i] = parameters[i].DefaultValue;

        var stub = Guard(name, () => MayUnload(method) ? Compile(method) : Stubs.GetOrAdd(method, Compile));
        return Guard((stub, method, receiver, arguments, name), static call => call.name, static call =>
        {
            try
            {
                return call.stub(call.receiver, call.arguments);
            }
            catch (Exception e) // wrapped as reflection wraps it, so that it is worded the same
            {
                throw new TargetInvocationException(e);
            }
        }, static call => AskedType(call.method, call.arguments));
    }
}
