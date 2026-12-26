using System.Buffers;
using Lispish;

namespace Lispish.Tests;

public class ScanningTests
{
    private static readonly SearchValues<char> Delimiters = SearchValues.Create("()[]");

    [Theory]
    [InlineData("abc)", 3)]
    [InlineData("System.Byte[] x", 13)]
    [InlineData("a[b", 1)]
    [InlineData("Dictionary<,>)", 13)]
    public void ANameEndsAtADelimiter(string text, int end) =>
        Assert.Equal(end, Scanning.EndOfName(text, 0, 0, Delimiters));

    [Theory]
    [InlineData("#| a |# x", 7)]
    [InlineData("#| #| |# |#x", 11)]
    [InlineData("#| open", 7)]
    public void ABlockCommentEndsWhereItIsClosed(string text, int end) =>
        Assert.Equal(end, Scanning.EndOfBlockComment(text, 0));
}
