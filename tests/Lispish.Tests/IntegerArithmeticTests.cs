using Lispish;

namespace Lispish.Tests;

// Pins down the results of integer arithmetic at the edges of long, so that a fast path for small integers keeps
// promoting to big integers and demoting back exactly where the general path does.
public class IntegerArithmeticTests
{
    private static string Eval(string source)
    {
        using var own = new Evaluator();
        return own.Eval(Parser.Parse(source)).ToSyntax();
    }

    [Theory]
    [InlineData("(+ 9223372036854775806 1)", "9223372036854775807")]
    [InlineData("(+ 9223372036854775807 1)", "9223372036854775808N")]
    [InlineData("(+ -9223372036854775808 -1)", "-9223372036854775809N")]
    [InlineData("(+ -9223372036854775808 9223372036854775807)", "-1")]
    [InlineData("(- -9223372036854775808 1)", "-9223372036854775809N")]
    [InlineData("(- 0 -9223372036854775808)", "9223372036854775808N")]
    [InlineData("(- -9223372036854775808)", "9223372036854775808N")]
    [InlineData("(- 9223372036854775807 -1)", "9223372036854775808N")]
    [InlineData("(* 4611686018427387904 2)", "9223372036854775808N")]
    [InlineData("(* 4611686018427387903 2)", "9223372036854775806")]
    [InlineData("(* -4611686018427387904 2)", "-9223372036854775808")]
    [InlineData("(* -9223372036854775808 -1)", "9223372036854775808N")]
    [InlineData("(* -1 -9223372036854775808)", "9223372036854775808N")]
    [InlineData("(* 3037000500 3037000500)", "9223372037000250000N")]
    [InlineData("(* 3037000499 3037000499)", "9223372030926249001")]
    [InlineData("(* 0 -9223372036854775808)", "0")]
    public void IntegersPromoteExactlyWhenTheyOverflow(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(/ 6 3)", "2")]
    [InlineData("(/ 7 2)", "7/2")]
    [InlineData("(/ -7 2)", "-7/2")]
    [InlineData("(/ 7 -2)", "-7/2")]
    [InlineData("(/ -9223372036854775808 -1)", "9223372036854775808N")]
    [InlineData("(/ -9223372036854775808 2)", "-4611686018427387904")]
    [InlineData("(/ 0 5)", "0")]
    [InlineData("(/ 5)", "1/5")]
    [InlineData("(/ -1)", "-1")]
    public void IntegerDivisionIsExact(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(+ 1 2 3 9223372036854775807)", "9223372036854775813N")]
    [InlineData("(+ 9223372036854775807 1 -1)", "9223372036854775807")]
    [InlineData("(- 9223372036854775808N 1 1)", "9223372036854775806")]
    [InlineData("(* 2 3 4 5)", "120")]
    public void ChainsKeepPromotingAndDemoting(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void DividingIntegersByZeroIsAnError()
    {
        var error = Assert.Throws<EvalException>(() => Eval("(/ 1 0)"));
        Assert.Equal("Division by zero", error.Detail);
    }

    [Theory]
    [InlineData("(quot 1 0)")]
    [InlineData("(rem 1 0)")]
    [InlineData("(mod 1 0)")]
    [InlineData("(quot 9223372036854775808N 0)")]
    public void WholeNumberDivisionByZeroSaysSo(string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal("Division by zero", error.Detail);
        Assert.IsType<DivideByZeroException>(error.InnerException);
    }

    [Theory]
    [InlineData("(/ 1 0)")]
    [InlineData("(/ 1.5M 0M)")]
    [InlineData("(quot 1 0)")]
    public void CodeThatCatchesADivisionByZeroIsToldThatItIsOne(string source) =>
        Assert.Equal("\"Division by zero\"",
            Eval($"(try {source} (catch System.DivideByZeroException e (.Message e)))"));
}

public class SmallIntegerTests
{
    [Theory]
    [InlineData(-128)]
    [InlineData(0)]
    [InlineData(1023)]
    public void SmallIntegersAreSharedRatherThanAllocatedEachTime(long n) =>
        Assert.Same(Numbers.Int(n), Numbers.Int(n));

    [Theory]
    [InlineData(-129)]
    [InlineData(1024)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void OtherIntegersHaveTheRightValue(long n) => Assert.Equal(n, Numbers.Int(n).Value);

    [Fact]
    public void ArithmeticOnSmallIntegersGivesTheSharedValue()
    {
        using var own = new Evaluator();
        Assert.Same(Numbers.Int(5), own.Eval(Parser.Parse("(+ 2 3)")));
    }
}

public class IntegerComparisonTests
{
    private static string Eval(string source)
    {
        using var own = new Evaluator();
        return own.Eval(Parser.Parse(source)).ToSyntax();
    }

    [Theory]
    [InlineData("(< 1 2)", "true")]
    [InlineData("(< 2 1)", "false")]
    [InlineData("(< 1 1)", "false")]
    [InlineData("(<= 1 1)", "true")]
    [InlineData("(> -1 -2)", "true")]
    [InlineData("(>= -2 -1)", "false")]
    [InlineData("(= 5 5)", "true")]
    [InlineData("(= 5 6)", "false")]
    [InlineData("(< -9223372036854775808 9223372036854775807)", "true")]
    [InlineData("(> -9223372036854775808 9223372036854775807)", "false")]
    [InlineData("(= -9223372036854775808 -9223372036854775808)", "true")]
    [InlineData("(< 9223372036854775807 9223372036854775808N)", "true")]
    [InlineData("(< 1 2 3 3)", "false")]
    [InlineData("(< 1 2 3 4)", "true")]
    public void IntegersCompareByValue(string source, string expected) => Assert.Equal(expected, Eval(source));
}
