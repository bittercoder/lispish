using System.Reflection;

namespace Lispish;

// +, -, *, /, <, >, <= and >= use the operators that a .NET type declares, as C# would.
internal static partial class DotNet
{
    /// <summary>Applies an operator, such as <c>op_Addition</c>, to operands at least one of which is a .NET object.</summary>
    public static bool TryOperator(string method, out SExprBase result, params SExprBase[] operands)
    {
        var methods = operands.Select(Natural)
            .Where(o => o is not null and not SExprBase)
            .Select(o => o!.GetType())
            .Distinct()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy))
            .Where(m => m.Name == method && m.IsSpecialName && !m.ContainsGenericParameters)
            .Distinct()
            .Where(m => Match(m, operands) is not null)
            .ToArray<MethodBase>();

        result = null!;
        if (methods.Length == 0) return false;
        result = Invoke(methods, null, operands, method);
        return true;
    }

    /// <summary>
    /// Negative, zero or positive, as for numbers, so far as the comparison written needs it; false if the values have
    /// no order. Without <see cref="IComparable"/> it is the type's operator of that name that answers, as two values
    /// may be neither less, greater nor equal.
    /// </summary>
    public static bool TryCompare(SExprBase a, SExprBase b, string comparison, out int order)
    {
        order = 0;
        var (x, y) = (Natural(a), Natural(b));
        if (x is IComparable comparable && y is not null && x.GetType() == y.GetType())
        {
            order = Guard("compare", () => comparable.CompareTo(y));
            return true;
        }

        var (method, holds) = comparison switch
        {
            "<" => ("op_LessThan", -1),
            ">" => ("op_GreaterThan", 1),
            "<=" => ("op_LessThanOrEqual", -1),
            _ => ("op_GreaterThanOrEqual", 1)
        };
        if (!TryOperator(method, out var answer, a, b)) return false;
        order = answer is BooleanValue { Value: true } ? holds : -holds;
        return true;
    }
}
