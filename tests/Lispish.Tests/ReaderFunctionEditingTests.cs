using Lispish;

namespace Lispish.Tests;

public class ReaderFunctionEditingTests
{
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

    [Theory]
    [InlineData("(map #(inc %) [|")]
    [InlineData("(map #(inc %), [|")]
    [InlineData("(map, #(inc %), |")]
    public void SignatureHelpCountsAFunctionAsOneArgument(string source)
    {
        var help = Help(source)!;

        Assert.Equal(("(map f coll & colls)", 1), (help.Label, help.Active));
    }

    [Fact]
    public void SignatureHelpInsideAFunctionIsOfItsCall() => Assert.Equal("(inc x)", Help("(map #(inc |) [1])")?.Label);

    [Theory]
    [InlineData("(def total 1) (map #(+ % tot|")]
    [InlineData("(def total 1) [1,tot|")]
    public void NamesAreCompleted(string source)
    {
        using var evaluator = new Evaluator();
        var (text, cursor) = At(source);

        Assert.Contains("total", new Completer(evaluator).Complete(text, cursor).Items);
    }

    [Theory]
    [InlineData("#(f 1)", ".1h.n1")]
    [InlineData("'#(f 1)", "..1..n1")]
    [InlineData("[1,2,]", "1n.n.1")]
    [InlineData("#C(1 2)", "..1n.n1")]
    public void AFunctionIsColouredAsACall(string text, string expected) =>
        Assert.Equal(expected, string.Concat(Highlighter.Classify(text).Select(style => style switch
        {
            Style.Head => 'h',
            Style.Bracket1 => '1',
            Style.Number => 'n',
            _ => '.'
        })));

    [Theory]
    [InlineData("[1, 2, 3]", "[1, 2, 3]\n")]
    [InlineData("[1 ,  2,]", "[1, 2,]\n")]
    [InlineData("{:a 1,\n:b 2}", "{:a 1,\n :b 2}\n")]
    [InlineData("{:a 1\n, :b 2}", "{:a 1\n , :b 2}\n")]
    [InlineData("(f a ; one, two\n, b)", "(f a ; one, two\n   , b)\n")]
    [InlineData("(def x [1]),\n(def y 2),", "(def x [1]),\n(def y 2),\n")]
    [InlineData("#(f   %,  %2)", "#(f %, %2)\n")]
    [InlineData("(map #(if %\n1 2) [true])", "(map #(if %\n          1 2) [true])\n")]
    public void TheFormatterKeepsCommas(string source, string formatted)
    {
        var result = Formatter.Format(source);

        Assert.Equal(formatted, result);
        Assert.Equal(formatted, Formatter.Format(result));
    }

    [Theory]
    [InlineData("(def f #(inc %\n(def g 1)", "(def f #(inc %))\n(def g 1)")]
    public void ParinferClosesAFunction(string source, string expected) =>
        Assert.Equal(expected, Parinfer.IndentMode(source, 0).Text);
}
