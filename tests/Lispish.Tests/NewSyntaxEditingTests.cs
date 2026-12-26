using Lispish;

namespace Lispish.Tests;

public class NewSyntaxEditingTests
{
    private const string CommonLisp = "(require lispish.common-lisp)\n";

    private static (string Source, int Cursor) At(string marked)
    {
        var cursor = marked.IndexOf('|');
        return cursor < 0 ? (marked, marked.Length) : (marked.Remove(cursor, 1), cursor);
    }

    private static SignatureLine? Help(string marked)
    {
        using var evaluator = new Evaluator();
        var (source, cursor) = At(marked);
        return new SignatureHelper(evaluator).At(source, cursor);
    }

    private static IReadOnlyList<string> Complete(string marked)
    {
        using var evaluator = new Evaluator();
        var (source, cursor) = At(marked);
        return new Completer(evaluator).Complete(source, cursor).Items;
    }

    private static string Styles(string text) => string.Concat(Highlighter.Classify(text).Select(style => style switch
    {
        Style.Head => 'h',
        Style.Text => 's',
        Style.Unmatched => 'x',
        Style.Bracket1 => '1',
        Style.Bracket2 => '2',
        Style.Bracket3 => '3',
        Style.Constant => 'k',
        Style.Number => 'n',
        Style.Keyword => 'w',
        _ => '.'
    }));

    [Theory]
    [InlineData("(map inc [1 |])", "(map f coll & colls)")]
    [InlineData("(map inc [|", "(map f coll & colls)")]
    [InlineData("(map inc {:a |})", "(map f coll & colls)")]
    [InlineData("(map inc #{1 |})", "(map f coll & colls)")]
    public void SignatureHelpInAVectorMapOrSetIsOfTheCallAroundIt(string source, string label) =>
        Assert.Equal(label, Help(source)?.Label);

    [Fact]
    public void AVectorAtTheTopLevelIsNotACall() => Assert.Null(Help("[map |]"));

    [Theory]
    [InlineData("{a 1 total}", "1..n......1")]
    [InlineData("{true}", "1kkkk1")]
    [InlineData("(f {:a 1})", "1h.2ww.n21")]
    [InlineData("(f #{true})", "1h..2kkkk21")]
    public void BracesAreBrackets(string text, string expected) => Assert.Equal(expected, Styles(text));

    [Fact]
    public void AClosingBraceEndsAName() => Assert.Contains("total", Complete("(define total 1) {:a tot|}"));

    [Theory]
    [InlineData("(define total 1) ~tot|")]
    [InlineData("(define total 1) ~@tot|")]
    [InlineData("(define total 1) (f @tot|")]
    [InlineData("(define total 1) [tot|")]
    public void ANameAfterAPrefixOrBracketIsCompleted(string source) => Assert.Contains("total", Complete(source));

    [Theory]
    [InlineData("(~abc)", "1....1", "1hhhh1")]
    [InlineData("(@a)", "1..1", "1hh1")]
    public void TildeAndAtArePartOfANameInCommonLisp(string text, string lispish, string commonLisp)
    {
        Assert.Equal(lispish, Styles(text));
        Assert.Equal(commonLisp, Styles(CommonLisp + text)[CommonLisp.Length..]);
    }
}
