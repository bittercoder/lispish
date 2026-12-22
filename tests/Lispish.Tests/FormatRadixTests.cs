using Lispish;

namespace Lispish.Tests;

/// <summary>Hex, octal, binary and ratios in the formatting functions.</summary>
public class FormatRadixTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(cl-format nil \"~x ~o ~b\" -255 -8 -5)", "\"-ff -10 -101\"")]
    [InlineData("(cl-format nil \"~x ~o ~b\" 0 0 0)", "\"0 0 0\"")]
    [InlineData("(cl-format nil \"~o\" 100000000000000000000)", "\"12657072742654304000000\"")]
    [InlineData("(cl-format nil \"~x\" 9223372036854775808)", "\"8000000000000000\"")]
    [InlineData("(cl-format nil \"~b\" -9223372036854775808)",
        "\"-1000000000000000000000000000000000000000000000000000000000000000\"")]
    [InlineData("(cj-format \"%o\" 100000000000000000000)", "\"12657072742654304000000\"")]
    [InlineData("(cj-format \"%x %X\" 9223372036854775808 9223372036854775808)", "\"8000000000000000 8000000000000000\"")]
    [InlineData("(cj-format \"%x %o\" -1 -1)", "\"ffffffffffffffff 1777777777777777777777\"")]
    [InlineData("(format \"{0:N2}|{0}\" 1/3)", "\"0.33|1/3\"")]
    [InlineData("($ (x 2/3) \"{x,6:N2}|\")", "\"  0.67|\"")]
    public void Formats(string source, string expected) => Assert.Equal(expected, Eval(source));
}
