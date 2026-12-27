using Lispish;

namespace Lispish.Tests;

/// <summary>The number, character and vector syntax that the reader takes from Common Lisp.</summary>
public class CommonLispReaderTests
{
    [Theory]
    [InlineData("#b111", 7L)]
    [InlineData("#B101", 5L)]
    [InlineData("#o111", 73L)]
    [InlineData("#x111", 273L)]
    [InlineData("#xFF", 255L)]
    [InlineData("#x-10", -16L)]
    [InlineData("0b111", 7L)]
    [InlineData("0o17", 15L)]
    [InlineData("-0b11", -3L)]
    public void RadixIntegersAreRead(string text, long expected) =>
        Assert.Equal(new IntValue(expected), Parser.Parse(text));

    [Theory]
    [InlineData("#b102")]
    [InlineData("#x")]
    [InlineData("#o8")]
    public void ABadRadixIntegerIsAParseError(string text) => Assert.Throws<ParseException>(() => Parser.Parse(text));

    [Theory]
    [InlineData("3.14159d0", 3.14159)]
    [InlineData("1d3", 1000.0)]
    [InlineData("-2.5D-1", -0.25)]
    public void DoubleExponentMarkersReadAsDoubles(string text, double expected) =>
        Assert.Equal(new DoubleValue(expected), Parser.Parse(text));

    [Theory]
    [InlineData("3.5s0", 3.5f)]
    [InlineData("1f2", 100f)]
    [InlineData("2.5S1", 25f)]
    public void SingleExponentMarkersReadAsFloats(string text, float expected) =>
        Assert.Equal(new FloatValue(expected), Parser.Parse(text));

    [Theory]
    [InlineData("1d")]
    [InlineData("d0")]
    [InlineData("1ds")]
    public void ANumberWithoutAnExponentIsNotAFloat(string text) => Assert.IsType<Symbol>(Parser.Parse(text));

    [Theory]
    [InlineData(@"#\u03BB", 0x3bb)]
    [InlineData(@"#\u03bb", 0x3bb)]
    [InlineData(@"#\x3bb", 0x3bb)]
    [InlineData(@"#\u0041", 0x41)]
    public void ACharacterIsReadFromFourHexDigits(string text, int codePoint) =>
        Assert.Equal(new CharacterValue(new System.Text.Rune(codePoint)), Readers.CommonLisp.ReadOne(text));

    [Theory]
    [InlineData(@"#\u03B")]
    [InlineData(@"#\u03BX")]
    [InlineData(@"#\uD800")]
    public void ABadUnicodeCharacterIsAParseError(string text) => Assert.Throws<ParseException>(() => Parser.Parse(text));

    [Fact]
    public void AnUnnamedLetterUStillReadsAsTheLetter() =>
        Assert.Equal(new CharacterValue(new System.Text.Rune('u')), Readers.CommonLisp.ReadOne(@"#\u"));

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("#C(1 2)", "#C(1 2)")]
    [InlineData("#c(1.5 -2)", "#C(1.5 -2)")]
    [InlineData("#C(1/2 0)", "#C(0.5 0)")]
    [InlineData("#C(1 -0.0)", "#C(1 -0.0)")]
    [InlineData("(+ #C(1 2) #C(6 -4))", "#C(7 -2)")]
    [InlineData("(- #C(1 2) #C(6 -4))", "#C(-5 6)")]
    [InlineData("(* #C(1 2) #C(3 4))", "#C(-5 10)")]
    [InlineData("(/ #C(1 2) #C(1 2))", "#C(1 0)")]
    [InlineData("(+ #C(1 2) 1)", "#C(2 2)")]
    [InlineData("(* 2 #C(1 2))", "#C(2 4)")]
    [InlineData("(+ 1.5 #C(1 2))", "#C(2.5 2)")]
    [InlineData("(+ #C(1 2) #C(3 4) #C(5 6))", "#C(9 12)")]
    [InlineData("(= #C(1 2) #C(1 2))", "true")]
    [InlineData("(= #C(1 2) #C(1 3))", "false")]
    [InlineData("(.Real #C(1 2))", "1.0")]
    public void ComplexNumbersAreReadAndDoArithmetic(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("#C(1)")]
    [InlineData("#C(1 2 3)")]
    [InlineData("#C(a 2)")]
    [InlineData("#C 1")]
    public void ABadComplexIsAParseError(string text) => Assert.Throws<ParseException>(() => Parser.Parse(text));
}
