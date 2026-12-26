using Lispish;

namespace Lispish.Tests;

public class ParseErrorKindTests
{
    [Theory]
    [InlineData("(a", ParseErrorKind.Incomplete, ')')]
    [InlineData("[a", ParseErrorKind.Incomplete, ']')]
    [InlineData("{:a", ParseErrorKind.Incomplete, '}')]
    [InlineData("#{1", ParseErrorKind.Incomplete, '}')]
    [InlineData("\"a", ParseErrorKind.Incomplete, null)]
    [InlineData("#| a", ParseErrorKind.Incomplete, null)]
    [InlineData(")", ParseErrorKind.Unexpected, null)]
    [InlineData("(a]", ParseErrorKind.Unexpected, null)]
    [InlineData("}", ParseErrorKind.Unexpected, null)]
    [InlineData("(a ')", ParseErrorKind.Other, null)]
    public void TheReaderSaysWhatKindOfErrorItIs(string text, object kind, char? missing)
    {
        var error = Assert.Throws<ParseException>(() => Parser.ParseAll(text));

        Assert.Equal((ParseErrorKind)kind, error.Kind);
        Assert.Equal(missing, error.Missing);
    }

    [Fact]
    public void WhetherMoreIsToComeDoesNotDependOnTheMessage()
    {
        ILispReader reader = Readers.Lispish;
        var error = new ParseException("the block goes on", 1, 1) { Kind = ParseErrorKind.Incomplete };

        Assert.True(reader.IsIncomplete(error));
    }
}
