using Lispish;

namespace Lispish.Tests;

public class BackslashCharacterTests
{
    [Theory]
    [InlineData(@"\a")]
    [InlineData(@"\(")]
    [InlineData(@"\)")]
    [InlineData(@"\[")]
    [InlineData(@"\""")]
    [InlineData(@"\\")]
    [InlineData(@"\;")]
    [InlineData(@"\😀")]
    [InlineData(@"\space")]
    [InlineData(@"\newline")]
    [InlineData(@"\tab")]
    [InlineData(@"\return")]
    [InlineData(@"\nul")]
    [InlineData(@"\u03BB")]
    [InlineData(@"\x41")]
    public void ABackslashReadsTheCharacterThatHashBackslashDoes(string text) =>
        Assert.Equal(Parser.Parse("#" + text), Parser.Parse(text));

    [Fact]
    public void ACharacterEndsAtADelimiter() => Assert.Equal(Parser.Parse("#(#\\a #\\space)"), Parser.Parse(@"[\a \space]"));

    [Theory]
    [InlineData(@"a\b")]
    [InlineData(@"/\")]
    public void ABackslashInsideANameIsPartOfIt(string name) => Assert.Equal(new Symbol(name), Parser.Parse(name));

    [Theory]
    [InlineData(@"\spce", @"Unknown character name '\spce'")]
    [InlineData(@"#\spce", @"Unknown character name '#\spce'")]
    [InlineData(@"\u{1F600}", @"Unknown character name '\u{1F600}'")]
    [InlineData(@"\", "Incomplete character literal")]
    [InlineData(@"\ a", "Incomplete character literal")]
    public void ABadCharacterIsReportedAsItWasWritten(string text, string message) =>
        Assert.Equal(message, Assert.Throws<ParseException>(() => Parser.Parse(text)).Detail);
}
