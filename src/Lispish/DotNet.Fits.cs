using System.Numerics;
using System.Text;

namespace Lispish;

internal static partial class DotNet
{
    // Whether a value is of a declared .NET type. Only what Lispish has to write another way is converted to fit.
    internal static bool IsOfType(SExprBase value, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (value is NilValue) return !type.IsValueType;
        if (value is RecordValue record && record.CannotBe(type)) return false;
        if (type.IsInstanceOfType(Natural(value)) || value is RecordValue && type.IsInstanceOfType(value)) return true;
        if (IsUnion(type)) return UnionCases(type).Any(held => IsOfType(value, held));

        return value switch
        {
            IntValue or BigIntValue or ByteValue or TypedValue { Value: sbyte or byte or short or ushort or int or uint
                or long or ulong or BigInteger } => IsWhole(type) && TryConvert(value, type, out _),
            CharacterValue => type == typeof(Rune) && TryConvert(value, type, out _),
            KeywordValue when type.IsEnum => TryConvert(value, type, out _),
            SetValue when type.IsEnum => TryConvert(value, type, out _),
            _ when Evaluator.IsCallable(value) && CanBeDelegate(value, type) => true,
            _ => HoldsItemsOf(value, type)
        };
    }

    private static bool IsWhole(Type type) =>
        WholeTypes.Contains(type) || type == typeof(Int128) || type == typeof(UInt128)
        || type == typeof(nint) || type == typeof(nuint);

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
