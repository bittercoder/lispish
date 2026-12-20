using System.Globalization;
using System.Numerics;
using Lispish;

namespace Lispish.Tests;

/// <summary>Converting to float or double rounds once, to the nearest value, with ties to even.</summary>
public class FloatingRoundingTests
{
    // One for each test: loading the core library for every conversion is slow enough to starve other tests.
    private readonly Evaluator _evaluator = new();

    private SExprBase Eval(string source) => _evaluator.Eval(Parser.Parse(source));
    private float ToFloat(string value) => ((FloatValue)Eval($"(float {value})")).Value;
    private double ToDouble(string value) => ((DoubleValue)Eval($"(double {value})")).Value;
    private static BigInteger Two(int power) => BigInteger.Pow(2, power);

    // 2^60 + 2^36 + 1 is just over halfway between two floats. Rounding to double first loses the + 1.
    private static readonly BigInteger JustOverHalf = Two(60) + Two(36) + 1;
    private static readonly float RoundedUp = MathF.BitIncrement(MathF.ScaleB(1, 60));

    [Fact]
    public void Float_FromRatio()
    {
        Assert.Equal(MathF.BitIncrement(1f), ToFloat($"{JustOverHalf}/{Two(60)}"));
        Assert.Equal(-MathF.BitIncrement(1f), ToFloat($"-{JustOverHalf}/{Two(60)}"));
    }

    [Fact]
    public void Float_FromInteger() => Assert.Equal(RoundedUp, ToFloat($"{JustOverHalf}"));

    [Fact]
    public void Float_FromBigInteger()
    {
        Assert.Equal(RoundedUp, ToFloat($"{JustOverHalf}N"));
        Assert.Equal(MathF.BitIncrement(MathF.ScaleB(1, 80)), ToFloat($"{Two(80) + Two(56) + 1}N"));
    }

    [Fact]
    public void Float_FromDecimal() => Assert.Equal(RoundedUp, ToFloat($"{JustOverHalf}M"));

    [Fact]
    public void Float_InArithmetic()
    {
        var sum = (FloatValue)Eval($"(+ {JustOverHalf} 0f)");
        Assert.Equal(RoundedUp, sum.Value);
    }

    [Theory]
    [InlineData("1/3", 1f / 3)]
    [InlineData("1/10", 0.1f)]
    [InlineData("340282366920938463463374607431768211456N", float.PositiveInfinity)] // 2^128
    [InlineData("-340282366920938463463374607431768211456N", float.NegativeInfinity)]
    [InlineData("0M", 0f)]
    public void Float_OrdinaryAndExtremeValues(string value, float expected) => Assert.Equal(expected, ToFloat(value));

    [Fact]
    public void Double_FromBigInteger()
    {
        // 2^80 + 2^27 is exactly halfway; one more must round up.
        Assert.Equal(Math.BitIncrement(Math.ScaleB(1, 80)), ToDouble($"{Two(80) + Two(27) + 1}N"));
        Assert.Equal(Math.ScaleB(1, 80), ToDouble($"{Two(80) + Two(27)}N"));
        Assert.Equal(Math.BitIncrement(Math.BitIncrement(Math.ScaleB(1, 80))), ToDouble($"{Two(80) + 3 * Two(27)}N"));
        Assert.Equal(double.PositiveInfinity, ToDouble($"{Two(1100)}N"));
    }

    [Fact]
    public void DecimalsConvertToTheSameValueAsParsingTheirText()
    {
        var random = new Random(1);
        for (var i = 0; i < 5_000; i++)
        {
            var value = new decimal(random.Next(int.MinValue, int.MaxValue), random.Next(int.MinValue, int.MaxValue),
                random.Next(int.MinValue, int.MaxValue) >> random.Next(32), random.Next(2) == 0, (byte)random.Next(29));
            var text = value.ToString(CultureInfo.InvariantCulture) + "M";

            Assert.Equal(double.Parse(text[..^1], CultureInfo.InvariantCulture), ToDouble(text));
            Assert.Equal(float.Parse(text[..^1], CultureInfo.InvariantCulture), ToFloat(text));
        }
    }
}
