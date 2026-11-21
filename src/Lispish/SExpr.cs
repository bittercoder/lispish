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
        for (var i = 0; i < Value.Length; i++)
        {
            var c = Value[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case var high when char.IsHighSurrogate(high) && i + 1 < Value.Length && char.IsLowSurrogate(Value[i + 1]):
                    sb.Append(high).Append(Value[++i]); // a valid pair is written as-is
                    break;
                case var other when char.IsControl(other) || char.IsSurrogate(other):
                    sb.Append("\\u").Append(((int)other).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default: sb.Append(c); break;
            }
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

/// <summary>
/// A symbol. Names are case-sensitive. Package-qualified symbols use Common Lisp syntax: <c>pkg:name</c> for an
/// external symbol and <c>pkg::name</c> when <see cref="IsInternal"/> is set.
/// </summary>
public record Symbol(string Name, string? Package = null, bool IsInternal = false) : AtomBase
{
    public override string ToSyntax() => Package is null ? Name : Package + (IsInternal ? "::" : ":") + Name;
}

/// <summary>A self-evaluating name written with a leading colon, such as <c>:a</c>. <see cref="Name"/> excludes the colon.</summary>
public record KeywordValue(string Name) : AtomBase
{
    public override string ToSyntax() => ":" + Name;
}

/// <summary>The <c>nil</c> value. It is distinct from the empty list <c>()</c>, as in Clojure.</summary>
public sealed record NilValue : AtomBase
{
    public static readonly NilValue Instance = new();

    private NilValue()
    {
    }

    public override string ToSyntax() => "nil";
}

/// <summary><c>true</c> or <c>false</c>.</summary>
public sealed record BooleanValue(bool Value) : AtomBase
{
    public static readonly BooleanValue True = new(true);
    public static readonly BooleanValue False = new(false);

    public override string ToSyntax() => Value ? "true" : "false";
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

    public override string ToSyntax()
    {
        // (quote x) is written 'x, and so on, which reads back as the same list.
        if (Values.Length == 2 && Values[0] is Symbol { Package: null } head && QuotePrefix(head.Name) is { } prefix)
        {
            var inner = Values[1].ToSyntax();
            // ",@x" would read back as unquote-splicing, so (unquote @x) keeps its long form.
            if (!(prefix == "," && inner.StartsWith('@')))
                return prefix + inner;
        }

        return "(" + string.Join(" ", Values.Select(x => x.ToSyntax())) + ")";
    }

    private static string? QuotePrefix(string name) => name switch
    {
        "quote" => "'",
        "quasiquote" => "`",
        "unquote" => ",",
        "unquote-splicing" => ",@",
        _ => null
    };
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

/// <summary>
/// Where a node starts in the source text: a 1-based line and a 1-based column counted in UTF-16 code units
/// (so a character outside the Basic Multilingual Plane occupies two columns). The default value, with line 0,
/// means the position is unknown, as for nodes that were built by hand rather than parsed.
/// </summary>
public readonly record struct SourcePosition(int Line, int Column)
{
    public bool IsKnown => Line > 0;

    public override string ToString() => IsKnown ? $"{Line}:{Column}" : "unknown";
}

public abstract record SExprBase
{
    /// <summary>
    /// Where this node starts in the source. Lists start at their <c>(</c>, quote forms at their prefix character
    /// (and the synthesized <c>quote</c> symbol shares that position), and everything else at its first character.
    /// It is not part of equality: two nodes with the same content are equal wherever they came from.
    /// </summary>
    public SourcePosition Position { get; init; }

    public abstract string ToSyntax();

    // Equality deliberately ignores Position. Derived records' generated equality calls this and then compares
    // their own members.
    public virtual bool Equals(SExprBase? other) => other is not null && EqualityContract == other.EqualityContract;

    public override int GetHashCode() => EqualityContract.GetHashCode();
}
