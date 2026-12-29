using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;

namespace Lispish;

// Enumerable's Sum, Average, Min and Max have an overload for each type a selector could return. A C# lambda says which
// it returns and a Lispish function doesn't, so the function is run first and what it returned chooses the overload.
internal static partial class DotNet
{
    private static bool TryAggregate(
        System.Collections.Generic.List<Candidate> candidates, IReadOnlyList<SExprBase> args, string name,
        [NotNullWhen(true)] out Candidate? chosen)
    {
        chosen = null;
        if (args is not [_, var function] || function is TypedValue || (function as BuiltinFunction)?.Async is not null
            || !IsFunction(function) && !Evaluator.IsLookup(function))
            return false;

        var taking = candidates.FirstOrDefault(c => IsAggregate(c.Method)
            && c.Targets[1] is { IsGenericType: true } target && target.GetGenericTypeDefinition() == typeof(Func<,>));
        if (taking is null || candidates.Any(c => !IsAggregate(c.Method))) return false;

        var item = taking.Targets[1].GetGenericArguments()[0];
        if (!TryConvert(function, typeof(Func<,>).MakeGenericType(item, typeof(object)), out var selector)) return false;

        var aggregate = taking.Method.Name;
        var results = Guard(name, () => (object?[])typeof(DotNet)
            .GetMethod(nameof(Results), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(item)
            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, [taking.Arguments[0], selector.Value], null)!);
        var values = OfOneType(results, aggregate, name);
        var method = Over(aggregate, values.GetType().GetElementType()!);
        chosen = new Candidate(method, [values], [], [], false, 0, ProfileOf(method));
        return true;
    }

    private static bool IsAggregate(MethodBase method) =>
        method.DeclaringType == typeof(Enumerable) && method.Name is "Sum" or "Average" or "Min" or "Max";

    private static object?[] Results<T>(IEnumerable<T> source, Func<T, object?> selector) =>
        source.Select(selector).ToArray();

    // An array of the results, all of one type, which is nullable if a result was nil, as .NET then passes over it.
    private static Array OfOneType(object?[] results, string aggregate, string name)
    {
        var given = results.OfType<object>().ToArray();
        var type = NumberType(given, name);
        if (type is null && aggregate is "Min" or "Max") type = ComparableType(given);
        if (type is null)
        {
            var other = ToLispish(given.First(r => !IsNumber(r))).ToSyntax();
            var needed = aggregate is "Min" or "Max" ? "numbers, or values of one type that can be compared" : "numbers";
            throw BadResults(
                $"{name}: the function must return {needed}, but it returned {other}", "Unusable results",
                $"the function returned {other}",
                aggregate is "Min" or "Max"
                    ? "Return numbers, or strings or dates, but one kind for every item. nil passes an item over."
                    : "Return a number from the function for every item, or nil to pass an item over.");
        }

        var element = type.IsValueType && given.Length < results.Length ? typeof(Nullable<>).MakeGenericType(type) : type;
        var values = Array.CreateInstance(element, results.Length);
        for (var i = 0; i < results.Length; i++)
            if (results[i] is { } result)
                values.SetValue(As(result, type), i);
        return values;
    }

    private static bool IsNumber(object value) => IsInteger(value) || value is float or double or decimal;

    private static bool IsInteger(object value) => value is byte or sbyte or short or ushort or int or uint or long;

    // The one type that all of the numbers can be, or null if they aren't all numbers.
    private static Type? NumberType(object[] values, string name)
    {
        if (!values.All(v => IsNumber(v) || v is BigInteger)) return null;
        if (values.Any(v => v is BigInteger)) return values.All(v => v is BigInteger || IsInteger(v)) ? typeof(BigInteger) : null;

        var real = values.FirstOrDefault(v => v is float or double);
        var exact = values.FirstOrDefault(v => v is decimal);
        if (real is not null && exact is not null)
        {
            var such = $"{ToLispish(real).ToSyntax()} and {ToLispish(exact).ToSyntax()}";
            throw BadResults(
                $"{name}: the function returned both doubles and decimals, such as {such}", "Mixed number types",
                $"the function returned both {such}",
                "Return one kind from the function, with (cast decimal value) or (cast double value).");
        }

        return real is not null ? typeof(double) : exact is not null ? typeof(decimal) : typeof(long);
    }

    private static Type? ComparableType(object[] values) =>
        values is [var first, ..] && first is IComparable && values.All(v => v.GetType() == first.GetType())
            ? first.GetType()
            : null;

    private static object As(object value, Type type) =>
        value.GetType() == type ? value
        : type == typeof(BigInteger) ? new BigInteger(Convert.ToInt64(value))
        : Convert.ChangeType(value, type);

    private static MethodInfo Over(string aggregate, Type element)
    {
        var named = typeof(Enumerable).GetMethods()
            .Where(m => m.Name == aggregate && m.GetParameters().Length == 1)
            .ToList();
        var source = typeof(IEnumerable<>).MakeGenericType(element);
        return named.FirstOrDefault(m => !m.IsGenericMethod && m.GetParameters()[0].ParameterType == source)
            ?? named.First(m => m.IsGenericMethod).MakeGenericMethod(element);
    }

    private static EvalException BadResults(string message, string title, string label, string hint) =>
        new(message, default)
        {
            Explain = _ => new Diagnostic(title) { Primary = new Label(default, label), Hint = hint }
        };
}
