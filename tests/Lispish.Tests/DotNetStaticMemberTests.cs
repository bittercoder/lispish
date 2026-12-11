using Lispish;

namespace Lispish.Tests;

public class DotNetStaticMemberTests
{
    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("System.Math:PI", "3.141592653589793")] // a constant field
    [InlineData("System.Int32:MaxValue", "2147483647")]
    [InlineData("System.UInt64:MaxValue", "18446744073709551615N")]
    [InlineData("System.Byte:MaxValue", "255b")]
    [InlineData("System.Single:MaxValue", "3.4028235E+38f")]
    [InlineData("System.Decimal:One", "1M")]
    [InlineData("System.Char:MaxValue", "#\\￿")]
    [InlineData("System.String:Empty", "\"\"")] // a readonly field
    [InlineData("System.BitConverter:IsLittleEndian", "true")]
    [InlineData("(+ 1 System.Int32:MaxValue)", "2147483648")]
    public void ValuesBecomeLispishValues(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("System.Text.Encoding:UTF8", "#<System.Text.UTF8Encoding>")]
    [InlineData("System.TimeSpan:Zero", "#<System.TimeSpan>")]
    [InlineData("System.DayOfWeek:Friday", "#<System.DayOfWeek>")]
    public void OtherValuesAreWrapped(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void NullBecomesNil() => Assert.Equal("nil", Eval("Lispish.Tests.StaticFixture:Nothing"));

    [Fact]
    public void APropertyIsReadEveryTime()
    {
        StaticFixture.Reads = 0;
        Assert.Equal("2", Eval("(define (f) Lispish.Tests.StaticFixture:Next) (f) (f)"));
    }

    [Fact]
    public void WrappedValuesAreEqualWhenTheObjectsAre() =>
        Assert.Equal("true", Eval("(= System.Text.Encoding:UTF8 System.Text.Encoding:UTF8)"));

    [Theory]
    [InlineData("Unknown .NET type: No.Such", "No.Such:Thing")]
    [InlineData("System.Math has no public static property or field named Nope", "System.Math:Nope")]
    [InlineData("System.Math has no public static property or field named pi", "System.Math:pi")]
    [InlineData("Calling .NET methods is not supported yet: System.Math:Abs", "System.Math:Abs")]
    [InlineData("Non-public .NET members are not accessible: System.Math::PI", "System.Math::PI")]
    [InlineData("Lispish.Tests.StaticFixture:Broken failed: it broke", "Lispish.Tests.StaticFixture:Broken")]
    public void Errors(string message, string source) => Fails(message, source);
}

public static class StaticFixture
{
    public static int Reads;
    public static int Next => ++Reads;
    public static string? Nothing => null;
    public static int Broken => throw new InvalidOperationException("it broke");
}
