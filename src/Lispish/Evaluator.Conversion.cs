using System.Numerics;

namespace Lispish;

// Conversions between numeric types. Each rounds once, from the exact value to the nearest result, ties to even.
public sealed partial class Evaluator
{
    internal static double ToDouble(SExprBase x) => x switch
    {
        DoubleValue d => d.Value,
        FloatValue f => f.Value,
        DecimalValue d => DecimalToDouble(d.Value),
        ByteValue b => b.Value,
        IntValue i => i.Value,
        BigIntValue b => RatioToDouble(b.Value, BigInteger.One),
        RatioValue r => RatioToDouble(r.Numerator, r.Denominator),
        _ => throw new InvalidOperationException()
    };

    // Not (float)ToDouble(x): rounding to double and then to float can give the wrong float.
    internal static float ToFloat(SExprBase x) => x switch
    {
        FloatValue f => f.Value,
        DoubleValue d => (float)d.Value,
        DecimalValue d => DecimalToFloat(d.Value),
        ByteValue b => b.Value,
        IntValue i => RatioToFloat(i.Value, BigInteger.One),
        BigIntValue b => RatioToFloat(b.Value, BigInteger.One),
        RatioValue r => RatioToFloat(r.Numerator, r.Denominator),
        _ => throw new InvalidOperationException()
    };

    // .NET's own decimal to float/double casts are not always correctly rounded.
    private static double DecimalToDouble(decimal value)
    {
        var (n, d) = DecimalToExact(value);
        return RatioToDouble(n, d);
    }

    private static float DecimalToFloat(decimal value)
    {
        var (n, d) = DecimalToExact(value);
        return RatioToFloat(n, d);
    }

    // 53 and 24 are the significand bits; -1074 and -149 the exponents of the lowest bit of a subnormal.
    internal static double RatioToDouble(BigInteger numerator, BigInteger denominator) =>
        RoundRatio(numerator, denominator, 53, -1074);

    // The result already has float precision, so the cast is exact (or infinity if too large).
    private static float RatioToFloat(BigInteger numerator, BigInteger denominator) =>
        (float)RoundRatio(numerator, denominator, 24, -149);

    // Rounds numerator/denominator, for a positive denominator, to the given binary precision. The parts can't be
    // converted separately: both may be out of range when their quotient is not.
    private static double RoundRatio(
        BigInteger numerator, BigInteger denominator, int significandBits, int smallestExponent)
    {
        if (numerator.IsZero) return 0;
        var n = BigInteger.Abs(numerator);
        var d = denominator;

        // Scale by a power of two so the integer quotient has a few more bits than the result keeps.
        var shift = significandBits + 2 - (int)(n.GetBitLength() - d.GetBitLength());
        if (shift >= 0) n <<= shift;
        else d <<= -shift;
        var quotient = BigInteger.DivRem(n, d, out var remainder);

        // Drop the extra bits (more of them for a subnormal), rounding on what is dropped and the remainder.
        var drop = Math.Max((int)quotient.GetBitLength() - significandBits, shift + smallestExponent);
        var kept = quotient >> drop;
        var dropped = quotient - (kept << drop);
        var half = BigInteger.One << (drop - 1);
        if (dropped > half || (dropped == half && (!remainder.IsZero || !kept.IsEven))) kept++;

        var magnitude = Math.ScaleB((double)kept, drop - shift); // infinity if too large
        return numerator.Sign < 0 ? -magnitude : magnitude;
    }

    // Overflow (a value too large for 28 digits, NaN, infinity) surfaces as an OverflowException.
    internal static decimal ToDecimal(SExprBase x) => x switch
    {
        DecimalValue d => d.Value,
        ByteValue b => b.Value,
        IntValue i => i.Value,
        BigIntValue b => (decimal)b.Value,
        RatioValue r => RatioToDecimal(r.Numerator, r.Denominator),
        DoubleValue or FloatValue => TryFloatingToDecimal(x, out var d) ? d : throw new OverflowException(),
        _ => throw new InvalidOperationException()
    };

    // The nearest decimal to numerator/denominator (ties to even), for a nonzero numerator and positive denominator.
    // As when converting from floating point, a value that is too large, or so small it would become zero, overflows.
    private static decimal RatioToDecimal(BigInteger numerator, BigInteger denominator)
    {
        const int maxScale = 28;
        var maxMantissa = (BigInteger.One << 96) - 1;

        // Use the most decimal places for which the digits still fit.
        for (var scale = maxScale; scale >= 0; scale--)
        {
            var mantissa = BigInteger.DivRem(
                BigInteger.Abs(numerator) * BigInteger.Pow(10, scale), denominator, out var remainder);
            var twice = remainder * 2;
            if (twice > denominator || (twice == denominator && !mantissa.IsEven)) mantissa++;
            if (mantissa > maxMantissa) continue;
            if (mantissa.IsZero) break;

            while (scale > 0 && mantissa % 10 == 0) // 1/4 is 0.25, not 0.2500000...
            {
                mantissa /= 10;
                scale--;
            }

            return new decimal(
                (int)(uint)(mantissa & uint.MaxValue),
                (int)(uint)((mantissa >> 32) & uint.MaxValue),
                (int)(uint)(mantissa >> 64),
                numerator.Sign < 0,
                (byte)scale);
        }

        throw new OverflowException();
    }
}
