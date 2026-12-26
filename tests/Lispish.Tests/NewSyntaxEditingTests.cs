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

public class SetEditingTests
{
    [Fact]
    public void ASetIsOneNodeThatStartsAtItsHash()
    {
        var call = Assert.Single(Syntax.Of("(f #{1} x)").Top);

        Assert.Equal([(NodeKind.Atom, 1), (NodeKind.Braces, 3), (NodeKind.Atom, 8)], call.Children.Select(n => (n.Kind, n.Start)));
    }

    [Fact]
    public void ASetIsOneArgumentOfACall()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn f [a b c] a)");

        Assert.Equal(1, new SignatureHelper(evaluator).At("(f #{1} ", 8)!.Active);
    }
}

public class NewSyntaxFormattingTests
{
    [Theory]
    [InlineData("(let [x 1\ny 2]\n(f x))", "(let [x 1\n      y 2]\n  (f x))")]
    [InlineData("[1\n2]", "[1\n 2]")]
    [InlineData("(def xs\n[(f 1)\n2])", "(def xs\n  [(f 1)\n   2])")]
    [InlineData("(defn f [a   b]\n(+ a b))", "(defn f [a b]\n  (+ a b))")]
    [InlineData("(defn f\n\"Doc.\"\n[a]\na)", "(defn f\n  \"Doc.\"\n  [a]\n  a)")]
    [InlineData("(defn-async f\n\"Doc.\"\n[a]\na)", "(defn-async f\n  \"Doc.\"\n  [a]\n  a)")]
    [InlineData("(map (fn [x]\nx) xs)", "(map (fn [x]\n       x) xs)")]
    [InlineData("`(let [y ~x]\n~@body)", "`(let [y ~x]\n   ~@body)")]
    [InlineData("(f @state   ~ x \\a \\( \\) \\[ \\space)", "(f @state ~x \\a \\( \\) \\[ \\space)")]
    [InlineData("{:a 1\n:b [2\n3]}", "{:a 1\n :b [2\n     3]}")]
    [InlineData("#{1\n2}", "#{1\n  2}")]
    [InlineData("(f System.Byte[]   Int32[,] String[][] x)", "(f System.Byte[] Int32[,] String[][] x)")]
    [InlineData("( f [ a ] { :b 1 } )", "(f [a] {:b 1})")]
    [InlineData("#(1   2 (f   3))", "#(1 2 (f 3))")]
    public void NewSyntaxIsLaidOut(string source, string expected)
    {
        Assert.Equal(expected + "\n", Formatter.Format(source));
        Assert.Equal(expected + "\n", Formatter.Format(expected + "\n"));
    }

    [Theory]
    [InlineData("[aaaa bbbb cccc]", "[aaaa\n bbbb\n cccc]")]
    [InlineData("(let [a 1 b 2] a)", "(let [a 1\n      b 2]\n  a)")]
    [InlineData("{:aaa 1 :bbb 2}", "{:aaa 1\n :bbb 2}")]
    public void ALineThatIsTooLongIsBroken(string source, string expected) =>
        Assert.Equal(expected + "\n", Formatter.Format(source, 10));

    [Fact]
    public void TildeAndAtArePartOfANameInCommonLisp() =>
        Assert.Equal("(require lispish.common-lisp)\n(f ~ a @b ,@c [1] \\d)\n",
            Formatter.Format("(require lispish.common-lisp)\n(f ~  a   @b ,@c [1]   \\d)"));
}

public class NewSyntaxParinferTests
{
    [Fact]
    public void AVectorStillClosesAfterAnArrayTypeInIt() =>
        Assert.Equal("(f [System.Byte[]\n    x])", Parinfer.IndentMode("(f [System.Byte[]]\n    x)", 0).Text);

    [Theory]
    [InlineData("(f System.Byte[]\n                              x)")]
    [InlineData("(f Int32[,]\n                              x)")]
    [InlineData("(f Int32[][]\n                              x)")]
    public void TheBracketsOfAnArrayTypeStayWithItsName(string text)
    {
        Assert.Equal(text, Parinfer.IndentMode(text, 0).Text);
        Assert.Equal(text, Parinfer.SmartMode(text, text, 0).Text);
        Assert.Equal(text, Parinfer.ParenMode(text, 0).Text);
    }

    [Theory]
    [InlineData("(let [x 1\n      y 2\n  x", "(let [x 1\n      y 2]\n  x)")]
    [InlineData("(defn f [a]\n  [a", "(defn f [a]\n  [a])")]
    [InlineData("[{:a 1\n  :b #{2", "[{:a 1\n  :b #{2}}]")]
    [InlineData("(f \\[ System.Byte[] ~@[x", "(f \\[ System.Byte[] ~@[x])")]
    public void IndentModeClosesVectors(string text, string expected) =>
        Assert.Equal(expected, Parinfer.IndentMode(text, 0).Text);

    [Theory]
    [InlineData("(let [x 1", "      ")]
    [InlineData("[1 2", " ")]
    [InlineData("(f [a]", "  ")]
    public void ANewLineInAVectorIsIndentedUnderItsItems(string text, string indent) =>
        Assert.Equal(indent, Parinfer.NextIndent(text, text.Length));

    [Theory]
    [InlineData("(f [a b", "])")]
    [InlineData("(f {:a [1", "]})")]
    [InlineData("(f #{\\] ~@[x", "]})")]
    public void TheClosersOfEveryBracketAreOffered(string text, string closers) =>
        Assert.Equal(closers, Brackets.Closers(text, text.Length));
}

public sealed class BreakpointReaderTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"lispish-{Guid.NewGuid():N}.lsp");

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void AConditionOfACommonLispFileIsReadByItsReader()
    {
        File.WriteAllText(_file, "(require lispish.common-lisp)\n(flow f)\n");
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(require lispish.common-lisp)\n(define ~ true)");
        var breakpoint = FlowBreakpoint.AtLine(_file, 2, "~");

        Assert.Null(breakpoint.Problem);
        Assert.True(breakpoint.Stops(evaluator, new IntValue(1), $"{_file}:2", out var problem));
        Assert.Null(problem);
    }
}

public class LaterEntryHighlightingTests
{
    [Fact]
    public void ALineTypedAfterRequiringCommonLispIsColouredByItsReader() =>
        Assert.Contains("\u001b[94m~abc", Highlighter.Render("(~abc)", 0, Evaluator.CoreForms, Readers.CommonLisp));
}
