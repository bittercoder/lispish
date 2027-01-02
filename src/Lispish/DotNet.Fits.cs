using System.Numerics;
using System.Text;

namespace Lispish;

internal static partial class DotNet
{
    // Whether a value is of a declared .NET type. Only what Lispish has to write another way is converted to fit.
    internal static bool IsOfType(SExprBase value, Type type)
    {
        var natural = Natural(value);
        if (natural is null)
            return !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (value is RecordValue record && record.CannotBe(type)) return false;
        if (type.IsInstanceOfType(natural) || value is RecordValue && type.IsInstanceOfType(value)) return true;
        if (IsUnion(type)) return IsOfCase(value, type);

        return value switch
        {
            IntValue or BigIntValue or ByteValue or TypedValue { Value: sbyte or byte or short or ushort or int or uint
                or long or ulong or BigInteger } => RangeOf(type) is var (min, max)
                    && Evaluator.Truncate(value is TypedValue t ? ToLispish(t.Value) : value) is var n && n >= min && n <= max
                || type == typeof(BigInteger),
            CharacterValue => type == typeof(Rune) && TryConvert(value, type, out _),
            KeywordValue or SetValue when type.IsEnum => TryConvert(value, type, out _),
            _ when Evaluator.IsCallable(value) && CanBeDelegate(value, type) => true,
            _ => HoldsItemsOf(value, type)
        };
    }

    // Apart, so that a value that is of the type allocates nothing for what reads it.
    private static bool IsOfCase(SExprBase value, Type union) => UnionCases(union).Any(held => IsOfType(value, held));

    /// <summary>Whether every value of one whole number type is in the range of another, or of BigInteger.</summary>
    internal static bool HoldsEveryWhole(Type wanted, Type given) => RangeOf(given) is var (low, high)
        && (wanted == typeof(BigInteger) || RangeOf(wanted) is var (min, max) && low >= min && high <= max);

    private static (BigInteger Min, BigInteger Max)? RangeOf(Type type)
    {
        foreach (var (whole, min, max) in Integrals)
            if (whole == type) return (min, max);
        if (type == typeof(Int128)) return ((BigInteger)Int128.MinValue, (BigInteger)Int128.MaxValue);
        if (type == typeof(UInt128)) return (BigInteger.Zero, (BigInteger)UInt128.MaxValue);
        if (type == typeof(nint)) return ((long)nint.MinValue, (long)nint.MaxValue);
        if (type == typeof(nuint)) return (BigInteger.Zero, (ulong)nuint.MaxValue);
        return null;
    }

    // A collection fits a read-only collection interface if each item fits what the interface holds.
    private static bool HoldsItemsOf(SExprBase value, Type type)
    {
        if (!type.IsInterface) return false;
        if (value is MapValue map && DictionaryTypes(type) is { } held)
            return map.Items.All(e => IsOfType(e.Key, held.Key) && IsOfType(e.Value, held.Value));
        if (value is SetValue set)
        {
            if (SetElement(type) is { } member) return set.Items.All(i => IsOfType(i, member));
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)) return false;
        }

        return IsList(value) && ElementTypeFor(type) is { } element && Items(value).All(i => IsOfType(i, element));
    }
}
