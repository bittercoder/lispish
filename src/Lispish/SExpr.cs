using System.Collections.Immutable;
using System.Numerics;
using System.Globalization;
using System.Text;

namespace Lispish;

public record IntValue(long Value) : AtomBase
{
    public override string ToSyntax() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Arbitrary-precision integer. Always written with an <c>N</c> suffix, so it is distinct from <see cref="IntValue"/>.</summary>
public record BigIntValue(BigInteger Value) : AtomBase
{
    public override string ToSyntax() => Value.ToString(CultureInfo.InvariantCulture) + "N";
}

/// <summary>
/// An exact fraction, always in lowest terms with a denominator greater than one. Create with
/// <see cref="Numbers.Ratio"/>, which reduces the fraction and collapses whole numbers to integers.
/// </summary>
public record RatioValue : AtomBase
{
    public BigInteger Numerator { get; }
    public BigInteger Denominator { get; }

    internal RatioValue(BigInteger numerator, BigInteger denominator)
    {
        Numerator = numerator;
        Denominator = denominator;
    }

    public override string ToSyntax() =>
        Numerator.ToString(CultureInfo.InvariantCulture) + "/" + Denominator.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Base-10 decimal, written with an <c>M</c> suffix. Backed by <see cref="decimal"/> (28-29 significant digits).</summary>
public record DecimalValue(decimal Value) : AtomBase
{
    public override string ToSyntax() => Value.ToString(CultureInfo.InvariantCulture) + "M";
}

public record StringValue(string Value) : AtomBase
{
    public override string ToSyntax()
    {
        var sb = new StringBuilder("\"");
        foreach (var c in Value)
        {
            sb.Append(c switch
            {
                '\\' => "\\\\",
                '"' => "\\\"",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => c.ToString()
            });
        }
        return sb.Append('"').ToString();
    }
}

public record FloatValue(float Value) : AtomBase
{
    public override string ToSyntax() => Value.ToString("R", CultureInfo.InvariantCulture) + "f";
}

/// <summary>The default fractional type: <c>1.5</c>, <c>2.0</c>, <c>1e3</c>, <c>##NaN</c>, <c>##Inf</c>, <c>##-Inf</c>.</summary>
public record DoubleValue(double Value) : AtomBase
{
    public override string ToSyntax()
    {
        if (double.IsNaN(Value)) return "##NaN";
        if (double.IsPositiveInfinity(Value)) return "##Inf";
        if (double.IsNegativeInfinity(Value)) return "##-Inf";

        // "R" gives the shortest string that round-trips; it may use exponent form (1E+20), which reads back as a double.
        var text = Value.ToString("R", CultureInfo.InvariantCulture);
        // Without a point or exponent this would read back as an integer.
        return text.AsSpan().IndexOfAny('.', 'E') >= 0 ? text : text + ".0";
    }
}

public record ByteValue(byte Value) : AtomBase
{
    public override string ToSyntax() => Value.ToString(CultureInfo.InvariantCulture) + "b";
}

/// <summary>A single Unicode code point, so characters outside the Basic Multilingual Plane (such as emoji) work.</summary>
public record CharacterValue(Rune Value) : AtomBase
{
    public override string ToSyntax() => Value.Value switch
    {
        ' ' => @"#\space",
        '\n' => @"#\newline",
        '\t' => @"#\tab",
        '\r' => @"#\return",
        '\0' => @"#\nul",
        _ when Rune.IsControl(Value) || Rune.IsWhiteSpace(Value) =>
            @"#\x" + Value.Value.ToString("x", CultureInfo.InvariantCulture),
        _ => @"#\" + Value
    };
}

public record Symbol(string Name) : AtomBase
{
    public override string ToSyntax() => Name;
}

public record List(ImmutableArray<SExprBase> Values) : SExprBase
{
    public List(params SExprBase[] values) : this(values.ToImmutableArray())
    {
    }

    // Records compare arrays by reference, so equality is defined element-wise here.
    public virtual bool Equals(List? other) =>
        other is not null && Values.AsSpan().SequenceEqual(other.Values.AsSpan());

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var v in Values) hash.Add(v);
        return hash.ToHashCode();
    }

    public override string ToSyntax() => "(" + string.Join(" ", Values.Select(x => x.ToSyntax())) + ")";
}

public abstract record AtomBase : SExprBase;

/// <summary>Helpers for building canonical numeric values.</summary>
public static class Numbers
{
    /// <summary>An <see cref="IntValue"/> when the value fits in a <c>long</c>, otherwise a <see cref="BigIntValue"/>.</summary>
    public static AtomBase Integer(BigInteger value) =>
        value >= long.MinValue && value <= long.MaxValue ? new IntValue((long)value) : new BigIntValue(value);

    /// <summary>
    /// A reduced fraction: <c>4/2</c> becomes the integer 2 and <c>2/-4</c> becomes <c>-1/2</c>.
    /// </summary>
    /// <exception cref="DivideByZeroException">The denominator is zero.</exception>
    public static AtomBase Ratio(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero) throw new DivideByZeroException("Ratio denominator is zero");
        if (denominator.Sign < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }

        var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
        if (!gcd.IsOne)
        {
            numerator /= gcd;
            denominator /= gcd;
        }

        return denominator.IsOne ? Integer(numerator) : new RatioValue(numerator, denominator);
    }
}

public abstract record SExprBase
{
    public abstract string ToSyntax();
}
