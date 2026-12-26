using Lispish;

namespace Lispish.Tests;

/// <summary>The editing tools do not yet know the newer syntax, so they leave text that uses it as it is.</summary>
public class EditorSafetyTests
{
    [Theory]
    [InlineData("(define v [1\n 2])")]
    [InlineData("`(a ~(f  x))")]
    [InlineData("`(a ~@xs  b)")]
    [InlineData("(f @(g)  x)")]
    [InlineData("(f \\(   x)")]
    [InlineData("(f \\\"   x)")]
    public void TheFormatterAndParinferLeaveWhatIsBalancedAlone(string text)
    {
        Assert.Equal(text, Formatter.Format(text));
        foreach (var mode in Enum.GetValues<Parinfer.Mode>())
            Assert.Equal(text, Parinfer.Apply(mode, text, text, text.Length).Text);
    }

    [Theory]
    [InlineData("(f [a", "(f [a")]
    [InlineData("(f [(g a", "(f [(g a")]
    [InlineData("(f \\(", "(f \\()")]
    [InlineData("(f \\\"", "(f \\\")")]
    [InlineData("(f [a]", "(f [a])")]
    [InlineData("(f @(g", "(f @(g))")]
    public void ParinferDoesNotCloseAListThroughAVectorOrACharacter(string typed, string shown) =>
        Assert.Equal(shown, Parinfer.IndentMode(typed, typed.Length).Text);

    [Theory]
    [InlineData("(f  System.Byte[]  x)", "(f System.Byte[] x)\n")]
    [InlineData("`(a  ,@b)", "`(a ,@b)\n")]
    [InlineData("(f  \"[~\"  #\\[  a@b) ; [", "(f \"[~\" #\\[ a@b) ; [\n")]
    public void WhatUsesNoneIsStillFormatted(string text, string formatted) =>
        Assert.Equal(formatted, Formatter.Format(text));

    [Fact]
    public void TheLineEditorAddsNoBracketsWhereTheReplsReaderHasNone()
    {
        var keys = new Queue<ConsoleKeyInfo>(
            "println (a\r".Select(c => new ConsoleKeyInfo(c, c == '\r' ? ConsoleKey.Enter : default, false, false, false)));
        var editor = new LineEditor(keys.Dequeue, new StringWriter(), () => 80, parinfer: true)
        {
            Capabilities = () => ReaderCapabilities.None
        };

        Assert.Equal("println (a", editor.ReadLine("> "));
    }
}
