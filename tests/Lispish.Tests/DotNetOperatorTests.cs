using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DotNetOperatorTests
{
    private const string Setup =
        "(define early (new System.DateTime 2020 1 1)) (define late (new System.DateTime 2020 1 3)) "
        + "(define hour (System.TimeSpan:FromHours 1.0)) ";

    [Theory]
    [InlineData("(< early late)", "true")]
    [InlineData("(> early late)", "false")]
    [InlineData("(<= early early late)", "true")]
    [InlineData("(>= early late)", "false")]
    [InlineData("(= early (new System.DateTime 2020 1 1))", "true")]
    [InlineData("(.TotalDays (- late early))", "2.0")]
    [InlineData("(.TotalHours (+ hour hour hour))", "3.0")]
    [InlineData("(.Day (+ early (- late early)))", "3")]
    [InlineData("(.Hour (- late hour))", "23")]
    [InlineData("(.TotalHours (* hour 2))", "2.0")]
    [InlineData("(.TotalHours (/ hour 2))", "0.5")]
    [InlineData("(/ hour hour)", "1.0")]
    [InlineData("(.TotalHours (- hour))", "-1.0")]
    [InlineData("(< (new System.Version 1 0) (new System.Version 2 0))", "true")]
    [InlineData("(< hour (+ hour hour))", "true")]
    public void Operates(string source, string expected) => Assert.Equal(expected, Eval(Setup + source));

    [Theory]
    [InlineData("+: cannot use #<System.DateTime> with #<System.DateTime>", "(+ early late)")]
    [InlineData("<: cannot compare #<System.DateTime> with 1", "(< early 1)")]
    [InlineData("-: cannot use #<System.Version>", "(- (new System.Version 1 0))")]
    public void Errors(string message, string source) => Fails(message, Setup + source);
}
