using Lispish;

namespace Lispish.Tests;

/// <summary>cj-format, which takes Clojure's % directives, format, which is .NET's, and the padding functions.</summary>
public class FormatStringTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(pad-left 4 7)", "\"   7\"")]
    [InlineData("(pad-right 4 \"ab\" #\\.)", "\"ab..\"")]
    [InlineData("(center 6 \"ab\")", "\"  ab  \"")]
    [InlineData("(center 5 \"ab\" #\\*)", "\"*ab**\"")]
    [InlineData("(pad-left 1 \"abc\")", "\"abc\"")]
    public void Padding(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(cj-format \"plain\")", "\"plain\"")]
    [InlineData("(cj-format \"\")", "\"\"")]
    [InlineData("(cj-format \"%s is %d\" \"Ann\" 41)", "\"Ann is 41\"")]
    [InlineData("(cj-format \"%s %S %s\" nil \"up\" '(1 \"a\"))", "\"nil UP (1 \\\"a\\\")\"")]
    [InlineData("(cj-format \"[%5s][%-5s][%.2s]\" \"ab\" \"cd\" \"efgh\")", "\"[   ab][cd   ][ef]\"")]
    [InlineData("(cj-format \"%05d %+d %,d %05d\" 42 42 1234567 -42)", "\"00042 +42 1,234,567 -0042\"")]
    [InlineData("(cj-format \"%d\" 10000000000000000000000)", "\"10000000000000000000000\"")]
    [InlineData("(cj-format \"%x %X %o\" 255 255 8)", "\"ff FF 10\"")]
    [InlineData("(cj-format \"%b %b %b %b\" true false nil 0)", "\"true false false true\"")]
    [InlineData("(cj-format \"%f %.2f %,.1f %.0f\" 1.5 3.14159 1234.56M 1/2)", "\"1.500000 3.14 1,234.6 0\"")]
    [InlineData("(cj-format \"%8.3f|%-8.1f|\" -1.5 2)", "\"  -1.500|2.0     |\"")]
    [InlineData("(cj-format \"%.2e\" 12345.0)", "\"1.23e+04\"")]
    [InlineData("(cj-format \"%c%c\" #\\h #\\i)", "\"hi\"")]
    [InlineData("(cj-format \"100%% %n.\")", "\"100% \\n.\"")]
    public void Format(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(cj-format \"%s %s\" 1)", "cj-format: not enough arguments for \"%s %s\"")]
    [InlineData("(cj-format \"%d\" 1.5)", "cj-format: %d needs an integer, got 1.5")]
    [InlineData("(cj-format \"%f\" \"a\")", "cj-format: %f needs a number, got \"a\"")]
    [InlineData("(cj-format \"%q\" 1)", "cj-format: unknown directive %q")]
    [InlineData("(cj-format \"50%\")", "cj-format: incomplete directive in \"50%\"")]
    public void Failures(string source, string message) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Theory]
    [InlineData("(format (System.Globalization.CultureInfo:GetCultureInfo \"de-DE\") \"{0:N2} {1}\" 1234.5 \"a\")", "\"1.234,50 a\"")]
    [InlineData("(format (System.Globalization.CultureInfo:GetCultureInfo \"de-DE\") \"{0}|{1}\" 1.5 nil)", "\"1,5|\"")]
    [InlineData("(format System.Globalization.CultureInfo:InvariantCulture \"plain\")", "\"plain\"")]
    public void FormatTakesACulture(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(format \"plain\")", "\"plain\"")]
    [InlineData("(format \"{0} is {1}\" \"Ann\" 41)", "\"Ann is 41\"")]
    [InlineData("(format \"{0,6:N2}|{1,-4}|{{}}\" 1234.5 \"ab\")", "\"1,234.50|ab  |{}\"")]
    [InlineData("(format \"{0}{1}{2}{3}{4}\" 1 2 3 4 5)", "\"12345\"")]
    [InlineData("(format \"[{0}]\" nil)", "\"[]\"")]
    public void DotNetFormat(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void DotNetFormatSaysWhatIsWrong() =>
        Assert.Throws<EvalException>(() => Eval("(format \"{1}\" 1)"));
}
