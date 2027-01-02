using System.Numerics;

namespace Lispish;

// The sized integers: which values have a size, the size that a declared type or a cast gives, and their ranges.
// A UInt64 has none, as its values do not all fit in the long that holds a sized one.
internal static class Sizes
{
    internal static IntSize Of(SExprBase value) => value switch
    {
        IntValue number => number.Size,
        ByteValue => IntSize.Byte,
        _ => IntSize.None
    };

    internal static BigInteger Whole(SExprBase value) => value is ByteValue b ? b.Value : ((IntValue)value).Value;

    internal static bool IsSigned(IntSize size) =>
        size is IntSize.SByte or IntSize.Int16 or IntSize.Int32 or IntSize.Int64;

    private static (long Min, long Max) Range(IntSize size) => size switch
    {
        IntSize.SByte => (sbyte.MinValue, sbyte.MaxValue),
        IntSize.Byte => (byte.MinValue, byte.MaxValue),
        IntSize.Int16 => (short.MinValue, short.MaxValue),
        IntSize.UInt16 => (ushort.MinValue, ushort.MaxValue),
        IntSize.Int32 => (int.MinValue, int.MaxValue),
        IntSize.UInt32 => (uint.MinValue, uint.MaxValue),
        _ => (long.MinValue, long.MaxValue)
    };

    private static bool Holds(IntSize wider, IntSize other) =>
        Range(wider) is var (low, high) && Range(other) is var (min, max) && min >= low && max <= high;

    // The size of what two give: the one that holds the other, and None where neither does, or either has no size.
    internal static IntSize Combine(IntSize a, IntSize b) =>
        a == IntSize.None || b == IntSize.None ? IntSize.None
        : Holds(a, b) ? a
        : Holds(b, a) ? b
        : IntSize.None;

    // A Byte that two Bytes make is a ByteValue, as they are, and prints as one.
    internal static SExprBase Make(BigInteger value, IntSize size, string name, bool asByte)
    {
        var (min, max) = Range(size);
        if (value < min || value > max) throw Overflow(value, size, name);
        return asByte ? new ByteValue((byte)value) : new IntValue((long)value) { Size = size };
    }

    private static EvalException Overflow(BigInteger value, IntSize size, string name)
    {
        var (min, max) = Range(size);
        var article = size is IntSize.SByte or IntSize.Int16 or IntSize.Int32 or IntSize.Int64 ? "an" : "a";
        var type = size.ToString();
        var remedy = name == "+" && size == IntSize.Byte
            ? "To total many bytes, start from an Integer, as in (reduce + 0 bytes)."
            : "An Integer has no range. Make one of them an Integer first, as in (+ a 0), or declare Integer.";
        return new EvalException($"{name}: {value} does not fit in {article} {type}", default)
        {
            Explain = _ => new Diagnostic("Integer overflow")
            {
                Primary = new Label(default, $"this gives {value}"),
                Text = $"{(article == "an" ? "An" : "A")} {type} holds {min} to {max}, and so does what two of them give.",
                Hint = remedy
            }
        };
    }

    private static IntSize Named(string name) => name switch
    {
        "SByte" or "System.SByte" => IntSize.SByte,
        "Byte" or "System.Byte" => IntSize.Byte,
        "Int16" or "System.Int16" => IntSize.Int16,
        "UInt16" or "System.UInt16" => IntSize.UInt16,
        "Int32" or "System.Int32" => IntSize.Int32,
        "UInt32" or "System.UInt32" => IntSize.UInt32,
        "Int64" or "System.Int64" => IntSize.Int64,
        _ => IntSize.None
    };

    // The value with a size, where it fits in it. A Byte stays a ByteValue.
    private static SExprBase Sized(SExprBase value, IntSize size)
    {
        if (size == IntSize.None || Of(value) == size) return value;
        var whole = Whole(value);
        var (min, max) = Range(size);
        return whole >= min && whole <= max ? new IntValue((long)whole) { Size = size, Position = value.Position } : value;
    }

    internal static SExprBase Cast(SExprBase value, Type type) =>
        value is IntValue ? Sized(value, Named(type.FullName ?? "")) : value;

    // A number that has been found to fit a declared type, with the size that the type asks for. An (or ...) that also
    // takes it as another type, such as Integer, asks for none, and neither does one with two sizes that hold it.
    internal static SExprBase Declared(SExprBase value, TypeExpr type)
    {
        switch (type)
        {
            case NamedType { Arguments.Count: 0 } named: return Sized(value, Named(named.Name));
            case BoundedType bounded: return Declared(value, bounded.Type);
            case WhereType where: return Declared(value, where.Type);
            case UnionType union:
            {
                TypeExpr? only = null;
                // Indexed, as an enumerator would be allocated at every call.
                for (var i = 0; i < union.Choices.Count; i++)
                {
                    var choice = union.Choices[i];
                    if (!Admit.Accepts(value, choice, static (_, _) => true)) continue;
                    if (only is not null) return value;
                    only = choice;
                }

                return only is null ? value : Declared(value, only);
            }
            default: return value;
        }
    }
}
