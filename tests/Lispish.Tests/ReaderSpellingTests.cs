using Lispish;

namespace Lispish.Tests;

public class ReaderSpellingTests
{
    [Theory]
    [InlineData("~@x", "~@")]
    [InlineData(",@x", null)]
    [InlineData("~x", "~")]
    [InlineData(",x", null)]
    [InlineData("[x]", "[")]
    [InlineData("#(x)", "#(")]
    [InlineData("x", null)]
    public void TheReaderSaysHowAFormWasWritten(string text, string? spelling) =>
        Assert.Equal(spelling, ((ILispReader)Readers.Lispish).Spelling(text, 0));
}
