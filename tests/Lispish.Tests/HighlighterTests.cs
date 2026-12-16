using Lispish;

namespace Lispish.Tests;

public class HighlighterTests
{
    // One letter for each character: h head, s string, c comment, x unmatched ")", 1-3 a bracket by depth, . plain.
    private static string Styles(string text) => string.Concat(Highlighter.Classify(text).Select(style => style switch
    {
        Style.Head => 'h',
        Style.Text => 's',
        Style.Comment => 'c',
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
    [InlineData("(map f xs)", "1hhh.....1")]
    [InlineData("(a (b (c (d))))", "1h.2h.3h.1h1321")] // colours repeat after three levels
    [InlineData("(define (f x", "1hhhhhh.2h..")] // unfinished input
    [InlineData("(a))", "1h1x")]
    [InlineData("(f 12 -3.5 :key a)", "1h.nn.nnnn.wwww..1")]
    [InlineData("(f nil true false nilly)", "1h.kkk.kkkk.kkkkk......1")]
    [InlineData("(p \"a (b)\" 1)", "1h.sssssss.n1")]
    [InlineData("(p \"a\\\" )", "1h.ssssss")] // an escaped quote doesn't end a string, which may be unfinished
    [InlineData("(a #\\( #\\))", "1h.sss.sss1")] // character literals are not brackets
    [InlineData("a ; (b\n(c)", "..cccc.1h1")]
    [InlineData("#| (a #| b |# |# (c)", "cccccccccccccccc.1h1")]
    [InlineData("#| (a", "ccccc")]
    [InlineData("'(a (b))", ".1..2h21")] // the first item of quoted data is not a method name
    [InlineData("( a)", "1.h1")]
    [InlineData("(f #(a b))", "1h..2...21")] // a vector's first item is not a method name
    [InlineData("(f #x1F #b101 #o7)", "1h.nnnn.nnnnn.nnn1")]
    [InlineData("(f 3.5d0 #\\u03BB)", "1h.nnnnn.sssssss1")]
    [InlineData("(f #C(1 2))", "1h...2n.n21")]
    [InlineData("((f) x)", "12h2..1")]
    [InlineData("(lambda (x) x)", "1hhhhhh.2.2..1")]
    [InlineData("(async-lambda (x) x)", "1hhhhhhhhhhhh.2.2..1")] // parameters are not a call
    [InlineData("(define-async (f x) (await x))", "1hhhhhhhhhhhh.2h..2.2hhhhh..21")]
    public void Classifies(string text, string expected) => Assert.Equal(expected, Styles(text));

    [Fact]
    public void RendersWithColourCodesAndResetsAtTheEnd() => Assert.Equal(
        "\u001b[33m(\u001b[94mf\u001b[0m \u001b[38;5;209m\"s\"\u001b[33m)\u001b[0m",
        Highlighter.Render("(f \"s\")"));

    [Fact]
    public void CanRenderTheEndOfALongerText() => Assert.Equal(
        "\u001b[38;5;209mb\"\u001b[33m)\u001b[0m", Highlighter.Render("(f \"a\nb\")", from: 6));
}

public class ReplHighlightingTests
{
    [Fact]
    public void TheReplReadsThroughTheEditorAndColoursResults()
    {
        var lines = new Queue<string?>(["(list \"a\"", ")", null]);
        var asked = new System.Collections.Generic.List<(string Prompt, string Before)>();
        var output = new StringWriter();

        Repl.Run(TextReader.Null, output, readLine: (prompt, before) =>
        {
            asked.Add((prompt, before));
            return lines.Dequeue();
        }, color: true);

        Assert.Equal(
            [(Repl.Prompt, ""), (Repl.ContinuationPrompt, "(list \"a\""), (Repl.Prompt, "")], asked);
        Assert.Contains(Highlighter.Render("(\"a\")"), output.ToString());
    }
}

public class BindingHighlightingTests
{
    private static string Heads(string text)
    {
        var styles = Highlighter.Classify(text);
        return string.Concat(text.Select((c, i) => styles[i] == Style.Head ? c : '.'));
    }

    // The first name in a list of bindings or parameters is not a call.
    [Theory]
    [InlineData("(let (x 1) (f x))", ".let........f....")]
    [InlineData("(let (x (g)) x)", ".let.....g.....")]
    [InlineData("(let ; why\n (x 1", ".let............")]
    [InlineData("(lambda (a & b) (f a))", ".lambda..........f....")]
    [InlineData("(let x (f))", ".let....f..")] // not a list of bindings, so what follows is as usual
    public void BindingsAndParametersAreNotCalls(string text, string expected) => Assert.Equal(expected, Heads(text));
}
