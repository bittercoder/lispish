using System.Globalization;
using System.Numerics;

namespace Lispish;

public sealed partial class Evaluator
{
    // ---- arithmetic
    // Contagion follows the broader representation. From narrowest to broadest:
    //   byte < int < bigint < decimal < ratio < float < double
    // so (+ 1.0 2.1 10b) is the same as (+ 1.0 2.1 10.0). Decimals sit below ratios because every decimal is exactly
    // a ratio, but not the other way round. Integers promote to big integers on overflow, and dividing integers gives
    // an exact ratio. Two sized integers give a sized one, which is an error to overflow (Sizes).
    //
    // One refinement keeps decimals from being degraded by float/double: when a decimal meets a float or double and the
    // decimal would NOT survive being converted to that type, but the float/double converts to a decimal without
    // changing its value, the result stays a decimal. So (+ 1.1234567890M 1.0f) is 2.1234567890M, not a float.
    // A float or double "converts faithfully" when its shortest round-trip text (what ToSyntax prints) is a decimal
    // that reads back as the identical float/double.

    private enum Rank { Byte, Int, BigInt, Decimal, Ratio, Float, Double }

    private enum Op { Add, Subtract, Multiply, Divide }

    private static Rank RankOf(SExprBase x, string name, int argument = 0, bool every = false) => x switch
    {
        ByteValue => Rank.Byte,
        IntValue => Rank.Int,
        BigIntValue => Rank.BigInt,
        DecimalValue => Rank.Decimal,
        RatioValue => Rank.Ratio,
        FloatValue => Rank.Float,
        DoubleValue => Rank.Double,
        _ => throw EvalException.Blaming($"{name}: expected a Number, but was given {x.ToSyntax()}, {Blame.Describe(x)}",
            new Blame(argument, name, "Number", x) { Every = every })
    };

    private static SExprBase Fold(IReadOnlyList<SExprBase> args, string name, long identity,
        Func<SExprBase, SExprBase, SExprBase> op)
    {
        if (args.Count == 0) return new IntValue(identity);
        var acc = args[0];
        if (acc is not DotNetObject) RankOf(acc, name, every: true);
        return Accumulate(args, op);
    }

    private static SExprBase FoldWithInverse(IReadOnlyList<SExprBase> args, string name,
        Func<SExprBase, SExprBase, SExprBase> op, Func<SExprBase, SExprBase> unary)
    {
        if (args.Count == 0) throw new EvalException($"{name} needs at least one argument", default);
        if (args.Count > 1) return Accumulate(args, op);
        try
        {
            return unary(args[0]);
        }
        catch (EvalException e) when (e.Blame is not null)
        {
            throw e.Reblame(0); // the other operand is the 0 or 1 that was put there
        }
    }

    private static SExprBase Accumulate(IReadOnlyList<SExprBase> args, Func<SExprBase, SExprBase, SExprBase> op)
    {
        var acc = args[0];
        var i = 1;
        try
        {
            for (; i < args.Count; i++) acc = op(acc, args[i]);
        }
        catch (EvalException e) when (e.Blame is { Argument: 1 })
        {
            throw e.Reblame(i);
        }

        return acc;
    }

    private static SExprBase Convert(IReadOnlyList<SExprBase> args, string name, Func<SExprBase, SExprBase> convert)
    {
        if (args.Count != 1) throw EvalException.Misused($"{name} takes exactly one argument");
        RankOf(args[0], name);
        return convert(args[0]);
    }

    private static SExprBase Add(SExprBase a, SExprBase b) => Arithmetic(a, b, "+", Op.Add);
    private static SExprBase Subtract(SExprBase a, SExprBase b) => Arithmetic(a, b, "-", Op.Subtract);
    private static SExprBase Multiply(SExprBase a, SExprBase b) => Arithmetic(a, b, "*", Op.Multiply);
    private static SExprBase Divide(SExprBase a, SExprBase b) => Arithmetic(a, b, "/", Op.Divide);
    private static SExprBase Negate(SExprBase a) =>
        Sizes.Of(a) is var size && Sizes.IsSigned(size) ? Sizes.Make(-(Int128)Sizes.Whole(a), size, "-", false)
        : a is not DotNetObject ? Subtract(new IntValue(0), a)
        : DotNet.TryOperator("op_UnaryNegation", out var negated, a) ? negated
        : throw new EvalException($"-: cannot use {a.ToSyntax()}", default);

    // Two ints are by far the commonest operands, so they skip the general path, which goes through BigInteger. Anything
    // that doesn't fit in a long, or isn't exact (an inexact division), is left to the general path.
    private static bool TryIntArithmetic(SExprBase a, SExprBase b, Op op, out SExprBase result)
    {
        result = null!;
        if (a is not IntValue { Value: var x } left || b is not IntValue { Value: var y } right) return false;
        if (left.Size != IntSize.None && right.Size != IntSize.None) return false;

        long value;
        switch (op)
        {
            case Op.Add:
                value = unchecked(x + y);
                if (((x ^ value) & (y ^ value)) < 0) return false;
                break;
            case Op.Subtract:
                value = unchecked(x - y);
                if (((x ^ y) & (x ^ value)) < 0) return false;
                break;
            case Op.Multiply:
                var high = Math.BigMul(x, y, out value);
                if (high != value >> 63) return false;
                break;
            default:
                // Only a whole-number quotient stays an int. Zero divisors and long.MinValue / -1 take the general path.
                if (y == 0 || y == -1 || x % y != 0) return false;
                value = x / y;
                break;
        }

        result = Numbers.Int(value);
        return true;
    }

    // False where either is an Integer or no whole number, where neither size holds the other, or where the quotient is
    // not whole. The result is then worked out as for any numbers, and has no size.
    private static bool TrySizedArithmetic(SExprBase a, SExprBase b, string name, Op op, out SExprBase result)
    {
        result = null!;
        var size = Sizes.Combine(Sizes.Of(a), Sizes.Of(b));
        if (size == IntSize.None) return false;
        // Twice the width of the largest size, so that nothing wraps.
        var (x, y) = ((Int128)Sizes.Whole(a), (Int128)Sizes.Whole(b));
        if (op == Op.Divide && (y == 0 || x % y != 0)) return false;
        var value = op switch { Op.Add => x + y, Op.Subtract => x - y, Op.Multiply => x * y, _ => x / y };
        result = Sizes.Make(value, size, name, a is ByteValue && b is ByteValue);
        return true;
    }

    private static SExprBase Arithmetic(SExprBase a, SExprBase b, string name, Op op)
    {
        if (TryIntArithmetic(a, b, op, out var fast)) return fast;
        if (TrySizedArithmetic(a, b, name, op, out var sized)) return sized;
        if (a is DotNetObject || b is DotNetObject)
        {
            var method = op switch
            {
                Op.Add => "op_Addition",
                Op.Subtract => "op_Subtraction",
                Op.Multiply => "op_Multiply",
                _ => "op_Division"
            };
            return DotNet.TryOperator(method, out var result, a, b) ? result
                : throw new EvalException($"{name}: cannot use {a.ToSyntax()} with {b.ToSyntax()}", default);
        }

        var rank = (Rank)Math.Max((int)RankOf(a, name, 0, every: true), (int)RankOf(b, name, 1, every: true));
        if (rank >= Rank.Float && TryDecimalKeepsFidelity(a, b, op, out var kept)) return kept;
        switch (rank)
        {
            case Rank.Double:
            {
                var (x, y) = (ToDouble(a), ToDouble(b));
                return new DoubleValue(op switch { Op.Add => x + y, Op.Subtract => x - y, Op.Multiply => x * y, _ => x / y });
            }
            case Rank.Float:
            {
                var (x, y) = (ToFloat(a), ToFloat(b));
                return new FloatValue(op switch { Op.Add => x + y, Op.Subtract => x - y, Op.Multiply => x * y, _ => x / y });
            }
            case Rank.Decimal:
            {
                var (x, y) = (ToDecimal(a), ToDecimal(b));
                return new DecimalValue(op switch { Op.Add => x + y, Op.Subtract => x - y, Op.Multiply => x * y, _ => x / y });
            }
            default: // byte, int, bigint and ratio are all exact
            {
                var (an, ad) = ToExact(a);
                var (bn, bd) = ToExact(b);
                var (n, d) = op switch
                {
                    Op.Add => (an * bd + bn * ad, ad * bd),
                    Op.Subtract => (an * bd - bn * ad, ad * bd),
                    Op.Multiply => (an * bn, ad * bd),
                    _ => (an * bd, ad * bn)
                };
                return Numbers.Ratio(n, d); // throws DivideByZeroException for x/0
            }
        }
    }

    private static bool TryDecimalKeepsFidelity(SExprBase a, SExprBase b, Op op, out SExprBase result)
    {
        result = null!;
        var aIsDecimal = a is DecimalValue;
        if (!aIsDecimal && b is not DecimalValue) return false;
        var (decimalOperand, other) = aIsDecimal ? (a, b) : (b, a);
        if (other is not (FloatValue or DoubleValue)) return false;

        var value = ((DecimalValue)decimalOperand).Value;
        // The floating type can hold the decimal faithfully: the normal rule (float/double wins) loses nothing.
        if (other is FloatValue ? SurvivesAsFloat(value) : SurvivesAsDouble(value)) return false;
        if (!TryFloatingToDecimal(other, out var converted)) return false;

        var (x, y) = aIsDecimal ? (value, converted) : (converted, value);
        result = new DecimalValue(op switch { Op.Add => x + y, Op.Subtract => x - y, Op.Multiply => x * y, _ => x / y });
        return true;
    }

    private static bool SurvivesAsFloat(decimal value) =>
        DecimalToFloat(value) is var f && float.IsFinite(f) && TryFloatingToDecimal(new FloatValue(f), out var back) && back == value;

    private static bool SurvivesAsDouble(decimal value) =>
        DecimalToDouble(value) is var d && double.IsFinite(d) && TryFloatingToDecimal(new DoubleValue(d), out var back) && back == value;

    // Uses the shortest text that round-trips (so 0.1 becomes 0.1M, not 0.1000000000000000055...). Fails for NaN,
    // infinities, values outside decimal's range, and values too small for it (which would round to zero).
    private static bool TryFloatingToDecimal(SExprBase x, out decimal result)
    {
        result = 0;
        var (text, roundTrips) = x switch
        {
            FloatValue f => (f.Value.ToString("R", CultureInfo.InvariantCulture),
                (Func<decimal, bool>)(d => DecimalToFloat(d) == f.Value)),
            DoubleValue v => (v.Value.ToString("R", CultureInfo.InvariantCulture),
                (Func<decimal, bool>)(d => DecimalToDouble(d) == v.Value)),
            _ => throw new InvalidOperationException()
        };
        return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result) && roundTrips(result);
    }

    private static (BigInteger N, BigInteger D) ToExact(SExprBase x) => x switch
    {
        ByteValue b => (b.Value, BigInteger.One),
        IntValue i => (i.Value, BigInteger.One),
        BigIntValue b => (b.Value, BigInteger.One),
        RatioValue r => (r.Numerator, r.Denominator),
        DecimalValue d => DecimalToExact(d.Value),
        _ => throw new InvalidOperationException()
    };

    // A decimal is mantissa / 10^scale, so it converts to a ratio exactly.
    private static (BigInteger N, BigInteger D) DecimalToExact(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var mantissa = new BigInteger((uint)bits[0]) | ((BigInteger)(uint)bits[1] << 32) | ((BigInteger)(uint)bits[2] << 64);
        return (value < 0 ? -mantissa : mantissa, BigInteger.Pow(10, (bits[3] >> 16) & 0xFF));
    }

    // Rounds toward zero.
    internal static BigInteger Truncate(SExprBase x)
    {
        switch (x)
        {
            case DoubleValue or FloatValue:
                var d = ToDouble(x);
                return double.IsFinite(d) ? new BigInteger(Math.Truncate(d)) : throw new EvalException($"Cannot convert {x.ToSyntax()} to an integer", default);
            case DecimalValue m:
                return new BigInteger(decimal.Truncate(m.Value));
            default:
                var (n, den) = ToExact(x);
                return BigInteger.Divide(n, den);
        }
    }
}
