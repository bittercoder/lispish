namespace Lispish.Playground.Tests;

public class HighlightingTests
{
    private static string[] Spans(string source) =>
        [.. Highlighting.Spans(source).Select(s => $"{s.Class}:{source.Substring(s.Start, s.Length)}")];

    [Fact]
    public void RunsOfOneStyle_AreSpans_AndPlainTextIsLeftOut() =>
        Assert.Equal(
            ["bracket1:(", "head:say", "string:\"hi\"", "bracket1:)", "comment:; bye"],
            Spans("(say \"hi\" x) ; bye"));

    [Fact]
    public void BracketsAreClassedByDepth_AndStrayOnesAsUnmatched() =>
        Assert.Equal(["bracket1:(", "bracket2:(", "bracket3:()", "bracket2:)", "bracket1:)", "unmatched:)"],
            Spans("((())))"));
}
