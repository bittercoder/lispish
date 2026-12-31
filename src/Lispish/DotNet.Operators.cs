using System.Reflection;

namespace Lispish;

// +, -, *, /, <, >, <= and >= use the operators that a .NET type declares, as C# would.
internal static partial class DotNet
{
    /// <summary>Applies an operator, such as <c>op_Addition</c>, to operands at least one of which is a .NET object.</summary>
    public static bool TryOperator(string method, out SExprBase result, params SExprBase[] operands)
    {
        result = null!;
        var methods = OperatorGroup(method, operands);
        if (methods.Length == 0 || !TryResolve(methods, operands, null, method, out var chosen)) return false;
        result = Call(chosen, null, method, operands);
        return true;
    }

    // The operators of that name on the types of the .NET operands, kept for the same types as the last call had.
    private static MethodBase[] OperatorGroup(string method, SExprBase[] operands)
    {
        var types = new List<Type>(operands.Length);
        foreach (var operand in operands)
            if (Natural(operand) is { } natural and not SExprBase && !types.Contains(natural.GetType()))
                types.Add(natural.GetType());
        if (types.Count == 0) return [];
        if (types.Count == 1) return OperatorsOf(types[0], method);
        if (!types.TrueForAll(IsFixed)) return Gather(method, types);
        var key = new OperatorKey(method, types.ToArray());
        return OperatorGroups.GetOrAdd(key, static k => Gather(k.Name, k.Types));
    }

    private static MethodBase[] Gather(string method, IEnumerable<Type> types) =>
        types.SelectMany(t => OperatorsOf(t, method)).Distinct().ToArray<MethodBase>();

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<OperatorKey, MethodBase[]> OperatorGroups = new();

    private sealed record OperatorKey(string Name, Type[] Types)
    {
        public bool Equals(OperatorKey? other) => other is not null && Name == other.Name && SameItems(Types, other.Types);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Name);
            foreach (var type in Types) hash.Add(type);
            return hash.ToHashCode();
        }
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
