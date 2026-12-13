using Lispish;

namespace Lispish.Tests;

/// <summary>format, which takes Clojure's % directives, and the padding functions.</summary>
public class FormatStringTests
{
    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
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
    [InlineData("(format \"plain\")", "\"plain\"")]
    [InlineData("(format \"\")", "\"\"")]
    [InlineData("(format \"%s is %d\" \"Ann\" 41)", "\"Ann is 41\"")]
    [InlineData("(format \"%s %S %s\" nil \"up\" '(1 \"a\"))", "\"nil UP (1 \\\"a\\\")\"")]
    [InlineData("(format \"[%5s][%-5s][%.2s]\" \"ab\" \"cd\" \"efgh\")", "\"[   ab][cd   ][ef]\"")]
    [InlineData("(format \"%05d %+d %,d %05d\" 42 42 1234567 -42)", "\"00042 +42 1,234,567 -0042\"")]
    [InlineData("(format \"%d\" 10000000000000000000000)", "\"10000000000000000000000\"")]
    [InlineData("(format \"%x %X %o %b\" 255 255 8 5)", "\"ff FF 10 101\"")]
    [InlineData("(format \"%f %.2f %,.1f %.0f\" 1.5 3.14159 1234.56M 1/2)", "\"1.500000 3.14 1,234.6 0\"")]
    [InlineData("(format \"%8.3f|%-8.1f|\" -1.5 2)", "\"  -1.500|2.0     |\"")]
    [InlineData("(format \"%.2e\" 12345.0)", "\"1.23e+04\"")]
    [InlineData("(format \"%c%c\" #\\h #\\i)", "\"hi\"")]
    [InlineData("(format \"100%% %n.\")", "\"100% \\n.\"")]
    public void Format(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(format \"%s %s\" 1)", "format: not enough arguments for \"%s %s\"")]
    [InlineData("(format \"%d\" 1.5)", "format: %d needs an integer, got 1.5")]
    [InlineData("(format \"%f\" \"a\")", "format: %f needs a number, got \"a\"")]
    [InlineData("(format \"%q\" 1)", "format: unknown directive %q")]
    [InlineData("(format \"50%\")", "format: incomplete directive in \"50%\"")]
    public void Failures(string source, string message) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);
}
