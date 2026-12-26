using Lispish;

namespace Lispish.Tests;

/// <summary>The editing tools keep the newer syntax what it was.</summary>
public class EditorSafetyTests
{
    [Theory]
    [InlineData("(define v [1\n 2])", "(define v [1\n           2])")]
    [InlineData("`(a ~(f  x))", "`(a ~(f x))")]
    [InlineData("`(a ~@xs  b)", "`(a ~@xs b)")]
    [InlineData("(f @(g)  x)", "(f @(g) x)")]
    [InlineData("(f \\(   x)", "(f \\( x)")]
    [InlineData("(f \\\"   x)", "(f \\\" x)")]
    public void TheFormatterSpacesWhatParinferLeavesAlone(string text, string formatted)
    {
        Assert.Equal(formatted + "\n", Formatter.Format(text));
        Assert.Equal(Parser.ParseAll(text).Select(f => f.ToSyntax()), Parser.ParseAll(formatted).Select(f => f.ToSyntax()));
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

/// <summary>Editors take names and their ranges from these, so that renaming changes a name and nothing beside it.</summary>
public class EditorStructureTests
{
    private static IEnumerable<string> Atoms(string text, List<Node> nodes) => nodes.SelectMany(n => n.Kind switch
    {
        NodeKind.Atom => [text[n.Start..n.End]],
        _ => Atoms(text, n.Children)
    });

    [Theory]
    [InlineData("(f [a b] c)", "f a b c")]
    [InlineData("(f ~a @c)", "f a c")]
    [InlineData("(f ,@a ~@b)", "f @a @b")] // the @ is how a splice is told from another unquote
    [InlineData("(f \\\" \\( \\a b)", "f b")]
    [InlineData("(f System.Byte[] Int32[,] [x[]])", "f System.Byte[] Int32[,] x[]")]
    public void TheNamesAreOnlyTheNames(string text, string names) =>
        Assert.Equal(names, string.Join(" ", Atoms(text, Syntax.Of(text).Top)));

    [Fact]
    public void AfterRequiringCommonLispAnAtSignIsPartOfAName() =>
        Assert.Contains("@c", Atoms("(require lispish.common-lisp)\n@c", Syntax.Of("(require lispish.common-lisp)\n@c").Top));

    [Theory]
    [InlineData("(f [a] \\\" b)")]
    [InlineData("]")]
    [InlineData("[[")]
    [InlineData("\\")]
    public void HighlightingGetsThroughIt(string text) => Assert.Equal(text.Length, Highlighter.Classify(text).Length);

    [Fact]
    public void AQuoteCharacterDoesNotStartAString() =>
        Assert.Equal(Style.Plain, Highlighter.Classify("(f \\\" b)", names: false)[6]);
}
