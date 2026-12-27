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
        Assert.Equal(Readers.CommonLisp.ReadOne("#" + text), Parser.Parse(text));

    [Theory]
    [InlineData("a", @"\a")]
    [InlineData("(", @"\(")]
    [InlineData("[", @"\[")]
    [InlineData("\\", @"\\")]
    [InlineData(";", @"\;")]
    [InlineData("😀", @"\😀")]
    [InlineData(" ", @"\space")]
    [InlineData("\n", @"\newline")]
    [InlineData("\t", @"\tab")]
    [InlineData("\r", @"\return")]
    [InlineData("\0", @"\nul")]
    [InlineData("\u001b", @"\x1b")]
    [InlineData("\u00a0", @"\xa0")]
    public void ACharacterIsWrittenWithABackslash(string value, string written)
    {
        var character = new CharacterValue(System.Text.Rune.GetRuneAt(value, 0));

        Assert.Equal(written, character.ToSyntax());
        Assert.Equal(character, Parser.Parse(written));
    }

    [Fact]
    public void EveryPunctuationCharacterReadsBackFromWhatIsWritten()
    {
        for (var c = '!'; c <= '~'; c++)
        {
            var written = new List([new CharacterValue(new System.Text.Rune(c)), new Symbol("x")]);
            Assert.Equal(written, Parser.Parse(written.ToSyntax()));
        }
    }

    [Fact]
    public void ACharacterEndsAtADelimiter() => Assert.Equal(Readers.CommonLisp.ReadOne("#(#\\a #\\space)"), Parser.Parse(@"[\a \space]"));

    [Theory]
    [InlineData(@"a\b")]
    [InlineData(@"/\")]
    public void ABackslashInsideANameIsPartOfIt(string name) => Assert.Equal(new Symbol(name), Parser.Parse(name));

    [Theory]
    [InlineData(@"\spce", @"Unknown character name '\spce'")]
    [InlineData(@"\u{1F600}", @"Unknown character name '\u{1F600}'")]
    [InlineData(@"\", "Incomplete character literal")]
    [InlineData(@"\ a", "Incomplete character literal")]
    public void ABadCharacterIsReportedAsItWasWritten(string text, string message) =>
        Assert.Equal(message, Assert.Throws<ParseException>(() => Parser.Parse(text)).Detail);

    [Fact]
    public void ABadCommonLispCharacterIsReportedAsItWasWritten() => Assert.Equal(
        @"Unknown character name '#\spce'",
        Assert.Throws<ParseException>(() => Readers.CommonLisp.ReadOne(@"#\spce")).Detail);
}
