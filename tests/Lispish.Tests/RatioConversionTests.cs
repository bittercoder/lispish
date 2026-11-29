using System.Numerics;
using Lispish;

namespace Lispish.Tests;

public class RatioConversionTests
{
    private static string Eval(string source) => new Evaluator().Eval(Parser.Parse(source)).ToSyntax();

    private static BigInteger Ten(int power) => BigInteger.Pow(10, power);
    private static BigInteger Two(int power) => BigInteger.Pow(2, power);

    private static double ToDouble(BigInteger numerator, BigInteger denominator) =>
        ((DoubleValue)new Evaluator().Eval(new List(new Symbol("double"), Numbers.Ratio(numerator, denominator)))).Value;

    [Fact]
    public void BothPartsTooLargeForADouble()
    {
        Assert.Equal(1.0, ToDouble(Ten(400), Ten(400) + 1));
        Assert.Equal(-1.0, ToDouble(-Ten(400), Ten(400) + 1));
        Assert.Equal(1.0 / 3, ToDouble(Ten(400) + 1, 3 * Ten(400)));
        Assert.Equal(1e100, ToDouble(Ten(400) + 1, Ten(300)));
    }

    [Fact]
    public void OnlyTheDenominatorTooLargeForADouble()
    {
        Assert.Equal(1e-310, ToDouble(Ten(20) + 1, Ten(330)));
        Assert.Equal(double.Epsilon, ToDouble(1, Two(1074)));
    }

    [Fact]
    public void OutOfRangeBecomesInfinityOrZero()
    {
        Assert.Equal(double.PositiveInfinity, ToDouble(Ten(400), 3));
        Assert.Equal(double.NegativeInfinity, ToDouble(-Ten(400), 3));
        Assert.Equal(0.0, ToDouble(1, Ten(400)));
    }

    [Fact]
    public void RoundsToTheNearestDouble_TiesToEven()
    {
        Assert.Equal(1.0, ToDouble(Two(53) + 1, Two(53)));                          // tie, down to even
        Assert.Equal(Math.BitIncrement(Math.BitIncrement(1.0)), ToDouble(Two(53) + 3, Two(53))); // tie, up to even
        Assert.Equal(Math.BitIncrement(1.0), ToDouble(Two(100) + Two(47) + 1, Two(100)));         // just over half
        Assert.Equal(0.0, ToDouble(1, Two(1075)));                                  // tie at the smallest subnormal
        Assert.Equal(double.Epsilon, ToDouble(3, Two(1076)));
    }

    [Fact]
    public void MatchesIeeeDivisionWhenBothPartsAreExactDoubles()
    {
        var random = new Random(1);
        for (var i = 0; i < 10_000; i++)
        {
            var n = random.NextInt64(-(1L << 53), 1L << 53);
            var d = random.NextInt64(2, 1L << random.Next(2, 53));
            if (n % d == 0) continue; // reduces to an integer, not a ratio
            Assert.Equal((double)n / d, ToDouble(n, d));
        }
    }

    [Theory]
    [InlineData("(< R 2.0)", "true")]
    [InlineData("(= R 1.0)", "true")]
    [InlineData("(+ R 1.0)", "2.0")]
    [InlineData("(float R)", "1f")]
    public void ComparisonArithmeticAndCastsUseTheFixedConversion(string template, string expected) =>
        Assert.Equal(expected, Eval(template.Replace("R", $"{Ten(400)}/{Ten(400) + 1}")));
}
