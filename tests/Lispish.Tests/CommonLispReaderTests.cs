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
}
