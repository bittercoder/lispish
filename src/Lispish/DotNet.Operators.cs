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

    /// <summary>Negative, zero or positive, as for numbers; false if the values have no order.</summary>
    public static bool TryCompare(SExprBase a, SExprBase b, out int order)
    {
        order = 0;
        var (x, y) = (Natural(a), Natural(b));
        if (x is IComparable comparable && y is not null && x.GetType() == y.GetType())
        {
            order = Guard("compare", () => comparable.CompareTo(y));
            return true;
        }

        if (!TryOperator("op_LessThan", out var less, a, b)) return false;
        if (less is BooleanValue { Value: true }) order = -1;
        else if (TryOperator("op_GreaterThan", out var more, a, b) && more is BooleanValue { Value: true }) order = 1;
        return true;
    }
}
