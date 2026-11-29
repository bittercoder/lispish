using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;

namespace Lispish;

/// <summary>An error raised while evaluating, carrying the source position of the offending expression.</summary>
public class EvalException(string message, SourcePosition position)
    : Exception(position.IsKnown ? $"{message} (line {position.Line}, column {position.Column})" : message)
{
    public SourcePosition Position { get; } = position;

    /// <summary>The message without the position suffix.</summary>
    public string Detail { get; } = message;
}

/// <summary>A function implemented in C#. It receives its already-evaluated arguments.</summary>
public sealed record BuiltinFunction(string Name, Func<IReadOnlyList<SExprBase>, SourcePosition, SExprBase> Body) : AtomBase
{
    public override string ToSyntax() => $"#<builtin {Name}>";
}

/// <summary>A user-defined function: its parameters, body, and the environment it was created in.</summary>
public sealed record ClosureValue(
    string? Name, ImmutableArray<string> Parameters, ImmutableArray<SExprBase> Body, Environment Environment) : AtomBase
{
    public override string ToSyntax() => Name is null ? "#<function>" : $"#<function {Name}>";
}

/// <summary>
/// A deliberately small evaluator: atoms evaluate to themselves, symbols are looked up in the environment, the special
/// forms <c>quote</c>, <c>define</c>, <c>if</c> and <c>lambda</c> are handled here, and any other list is a call to a builtin function.
/// </summary>
public sealed partial class Evaluator
{
    private readonly Environment _global = new();
    private int _depth;

    /// <summary>How deeply function calls may nest before evaluation fails with an error instead of overflowing the stack.</summary>
    public int MaxCallDepth { get; init; } = 10_000;

    public Evaluator()
    {
        DefineBuiltin("+", args => Fold(args, "+", 0, Add));
        DefineBuiltin("*", args => Fold(args, "*", 1, Multiply));
        DefineBuiltin("-", args => FoldWithInverse(args, "-", Subtract, Negate));
        DefineBuiltin("/", args => FoldWithInverse(args, "/", Divide, x => Divide(new IntValue(1), x)));

        // Explicit conversions, e.g. (double 1/3) or (decimal 1/4).
        DefineBuiltin("double", args => Convert(args, "double", x => new DoubleValue(ToDouble(x))));
        DefineBuiltin("float", args => Convert(args, "float", x => new FloatValue((float)ToDouble(x))));
        DefineBuiltin("decimal", args => Convert(args, "decimal", x => new DecimalValue(ToDecimal(x))));
        DefineBuiltin("int", args => Convert(args, "int", x => Numbers.Integer(Truncate(x))));
        DefineBuiltin("byte", args => Convert(args, "byte", x =>
        {
            var n = Truncate(x);
            return n >= 0 && n <= 255 ? new ByteValue((byte)n) : throw new EvalException($"byte: {n} is out of range (0-255)", default);
        }));

        DefineComparisons();
    }

    private void DefineBuiltin(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body) =>
        _global.Define(name, new BuiltinFunction(name, (args, _) => body(args)));

    /// <summary>Evaluates in the global environment, where <c>define</c> creates its bindings.</summary>
    public SExprBase Eval(SExprBase expr) => Eval(expr, _global);

    private SExprBase Eval(SExprBase expr, Environment env)
    {
        switch (expr)
        {
            case Symbol { Package: not null } s:
                throw new EvalException($"Package-qualified symbols are not supported yet: {s.ToSyntax()}", s.Position);
            case Symbol s:
                return env.TryLookup(s.Name, out var value)
                    ? value
                    : throw new EvalException($"Unbound symbol: {s.Name}", s.Position);
            case List { Values.Length: 0 } empty:
                return empty;
            case List list:
                return EvalCall(list, env);
            default:
                return expr; // numbers, strings, characters, keywords, nil and booleans evaluate to themselves
        }
    }

    private SExprBase EvalCall(List list, Environment env)
    {
        var head = list.Values[0];
        if (head is Symbol { Name: "quote", Package: null })
        {
            return list.Values.Length == 2
                ? list.Values[1]
                : throw new EvalException("quote takes exactly one argument", list.Position);
        }

        if (head is Symbol { Name: "define", Package: null })
            return EvalDefine(list, env);

        if (head is Symbol { Name: "if", Package: null })
            return EvalIf(list, env);

        if (head is Symbol { Name: "lambda", Package: null })
            return EvalLambda(list, env);

        var callee = Eval(head, env);
        if (callee is not (BuiltinFunction or ClosureValue))
            throw new EvalException($"Not a function: {head.ToSyntax()}", head.Position);

        var args = new SExprBase[list.Values.Length - 1];
        for (var i = 0; i < args.Length; i++) args[i] = Eval(list.Values[i + 1], env);
        if (callee is ClosureValue closure) return Apply(closure, args, list.Position);

        try
        {
            return ((BuiltinFunction)callee).Body(args, list.Position);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw new EvalException(e.Detail, list.Position); // builtins don't know where they were called from
        }
        catch (DivideByZeroException)
        {
            throw new EvalException("Division by zero", list.Position);
        }
        catch (OverflowException)
        {
            throw new EvalException("Numeric overflow", list.Position);
        }
    }

    // (lambda (param...) body...) creates a closure over the current environment.
    private static SExprBase EvalLambda(List list, Environment env)
    {
        if (list.Values.Length < 3 || list.Values[1] is not List parameters)
            throw new EvalException("lambda expects (lambda (parameter...) body...)", list.Position);
        return MakeClosure(null, parameters.Values.AsSpan(), list.Values.AsSpan()[2..], env, list.Position);
    }

    private static ClosureValue MakeClosure(
        string? name, ReadOnlySpan<SExprBase> parameters, ReadOnlySpan<SExprBase> body, Environment env, SourcePosition at)
    {
        if (body.IsEmpty) throw new EvalException("A function needs at least one body expression", at);

        var names = ImmutableArray.CreateBuilder<string>(parameters.Length);
        foreach (var parameter in parameters)
        {
            if (parameter is not Symbol { Package: null } symbol)
                throw new EvalException($"Parameters must be symbols, got {parameter.ToSyntax()}", parameter.Position);
            if (names.Contains(symbol.Name))
                throw new EvalException($"Duplicate parameter: {symbol.Name}", symbol.Position);
            names.Add(symbol.Name);
        }

        return new ClosureValue(name, names.MoveToImmutable(), ImmutableArray.Create(body), env);
    }

    private SExprBase Apply(ClosureValue closure, SExprBase[] args, SourcePosition at)
    {
        if (args.Length != closure.Parameters.Length)
        {
            var name = closure.Name is null ? "function" : $"function {closure.Name}";
            throw new EvalException(
                $"The {name} takes {closure.Parameters.Length} argument(s) but was given {args.Length}", at);
        }

        if (_depth >= MaxCallDepth) throw new EvalException($"Call depth exceeded {MaxCallDepth}", at);

        var scope = new Environment(closure.Environment);
        for (var i = 0; i < args.Length; i++) scope.Define(closure.Parameters[i], args[i]);

        _depth++;
        try
        {
            var result = (SExprBase)NilValue.Instance;
            foreach (var expression in closure.Body) result = Eval(expression, scope);
            return result;
        }
        finally
        {
            _depth--;
        }
    }

    // (if test then [else]) evaluates only the branch it takes. A missing else gives nil.
    private SExprBase EvalIf(List list, Environment env)
    {
        if (list.Values.Length is not (3 or 4))
            throw new EvalException("if expects (if test then) or (if test then else)", list.Position);

        if (IsTruthy(Eval(list.Values[1], env))) return Eval(list.Values[2], env);
        return list.Values.Length == 4 ? Eval(list.Values[3], env) : NilValue.Instance;
    }

    /// <summary>Only <c>nil</c> and <c>false</c> are false; everything else, including 0 and "", is true.</summary>
    public static bool IsTruthy(SExprBase value) => value is not (NilValue or BooleanValue { Value: false });

    // (define name expr) and (define (name param...) body...) bind name in the current scope and return the symbol,
    // so the REPL echoes the name. The second form is shorthand for (define name (lambda (param...) body...)).
    private SExprBase EvalDefine(List list, Environment env)
    {
        if (list.Values.Length >= 2 && list.Values[1] is List { Values.Length: > 0 } signature)
        {
            if (signature.Values[0] is not Symbol { Package: null } functionName)
                throw new EvalException($"define: expected a function name, got {signature.Values[0].ToSyntax()}", signature.Values[0].Position);
            env.Define(functionName.Name,
                MakeClosure(functionName.Name, signature.Values.AsSpan()[1..], list.Values.AsSpan()[2..], env, list.Position));
            return functionName;
        }

        if (list.Values.Length != 3)
            throw new EvalException("define expects (define name expression) or (define (name parameter...) body...)", list.Position);
        if (list.Values[1] is not Symbol { Package: null } name)
            throw new EvalException($"define: expected a symbol to define, got {list.Values[1].ToSyntax()}", list.Values[1].Position);

        var value = Eval(list.Values[2], env);
        // A function bound to a name is shown by that name.
        if (value is ClosureValue { Name: null } anonymous) value = anonymous with { Name = name.Name };
        env.Define(name.Name, value);
        return name;
    }

    // ---- arithmetic
    // Contagion follows the broader representation. From narrowest to broadest:
    //   byte < int < bigint < decimal < ratio < float < double
    // so (+ 1.0 2.1 10b) is the same as (+ 1.0 2.1 10.0). Decimals sit below ratios because every decimal is exactly
    // a ratio, but not the other way round. Integers (including bytes) promote to big integers on overflow, and
    // dividing integers gives an exact ratio. Bytes widen to int when combined with each other, so (+ 200b 100b) is 300.
    //
    // One refinement keeps decimals from being degraded by float/double: when a decimal meets a float or double and the
    // decimal would NOT survive being converted to that type, but the float/double converts to a decimal without
    // changing its value, the result stays a decimal. So (+ 1.1234567890M 1.0f) is 2.1234567890M, not a float.
    // A float or double "converts faithfully" when its shortest round-trip text (what ToSyntax prints) is a decimal
    // that reads back as the identical float/double.

    private enum Rank { Byte, Int, BigInt, Decimal, Ratio, Float, Double }

    private enum Op { Add, Subtract, Multiply, Divide }

    private static Rank RankOf(SExprBase x, string name) => x switch
    {
        ByteValue => Rank.Byte,
        IntValue => Rank.Int,
        BigIntValue => Rank.BigInt,
        DecimalValue => Rank.Decimal,
        RatioValue => Rank.Ratio,
        FloatValue => Rank.Float,
        DoubleValue => Rank.Double,
        _ => throw new EvalException($"{name}: not a number: {x.ToSyntax()}", x.Position)
    };

    private static SExprBase Fold(IReadOnlyList<SExprBase> args, string name, long identity,
        Func<SExprBase, SExprBase, SExprBase> op)
    {
        if (args.Count == 0) return new IntValue(identity);
        var acc = args[0];
        RankOf(acc, name);
        for (var i = 1; i < args.Count; i++) acc = op(acc, args[i]);
        return acc;
    }

    private static SExprBase FoldWithInverse(IReadOnlyList<SExprBase> args, string name,
        Func<SExprBase, SExprBase, SExprBase> op, Func<SExprBase, SExprBase> unary)
    {
        if (args.Count == 0) throw new EvalException($"{name} needs at least one argument", default);
        if (args.Count == 1) return unary(args[0]);
        var acc = args[0];
        for (var i = 1; i < args.Count; i++) acc = op(acc, args[i]);
        return acc;
    }

    private static SExprBase Convert(IReadOnlyList<SExprBase> args, string name, Func<SExprBase, SExprBase> convert)
    {
        if (args.Count != 1) throw new EvalException($"{name} takes exactly one argument", default);
        RankOf(args[0], name);
        return convert(args[0]);
    }

    private static SExprBase Add(SExprBase a, SExprBase b) => Arithmetic(a, b, "+", Op.Add);
    private static SExprBase Subtract(SExprBase a, SExprBase b) => Arithmetic(a, b, "-", Op.Subtract);
    private static SExprBase Multiply(SExprBase a, SExprBase b) => Arithmetic(a, b, "*", Op.Multiply);
    private static SExprBase Divide(SExprBase a, SExprBase b) => Arithmetic(a, b, "/", Op.Divide);
    private static SExprBase Negate(SExprBase a) => Subtract(new IntValue(0), a);

    private static SExprBase Arithmetic(SExprBase a, SExprBase b, string name, Op op)
    {
        var rank = (Rank)Math.Max((int)RankOf(a, name), (int)RankOf(b, name));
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
                var (x, y) = ((float)ToDouble(a), (float)ToDouble(b));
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
        (float)value is var f && float.IsFinite(f) && TryFloatingToDecimal(new FloatValue(f), out var back) && back == value;

    private static bool SurvivesAsDouble(decimal value) =>
        (double)value is var d && double.IsFinite(d) && TryFloatingToDecimal(new DoubleValue(d), out var back) && back == value;

    // Uses the shortest text that round-trips (so 0.1 becomes 0.1M, not 0.1000000000000000055...). Fails for NaN,
    // infinities, values outside decimal's range, and values too small for it (which would round to zero).
    private static bool TryFloatingToDecimal(SExprBase x, out decimal result)
    {
        result = 0;
        var (text, roundTrips) = x switch
        {
            FloatValue f => (f.Value.ToString("R", CultureInfo.InvariantCulture),
                (Func<decimal, bool>)(d => (float)d == f.Value)),
            DoubleValue v => (v.Value.ToString("R", CultureInfo.InvariantCulture),
                (Func<decimal, bool>)(d => (double)d == v.Value)),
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

    private static double ToDouble(SExprBase x) => x switch
    {
        DoubleValue d => d.Value,
        FloatValue f => f.Value,
        DecimalValue d => (double)d.Value,
        ByteValue b => b.Value,
        IntValue i => i.Value,
        BigIntValue b => (double)b.Value,
        RatioValue r => RatioToDouble(r.Numerator, r.Denominator),
        _ => throw new InvalidOperationException()
    };

    // The nearest double to numerator/denominator (ties to even), for a positive denominator. The parts can't be
    // converted separately: both may be beyond double's range when their quotient is not.
    private static double RatioToDouble(BigInteger numerator, BigInteger denominator)
    {
        const int significandBits = 53;
        const int smallestExponent = -1074; // of the lowest bit of a subnormal double

        var n = BigInteger.Abs(numerator);
        var d = denominator;

        // Scale by a power of two so the integer quotient has a few more bits than a double keeps.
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
    private static decimal ToDecimal(SExprBase x) => x switch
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

    // Rounds toward zero.
    private static BigInteger Truncate(SExprBase x)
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
