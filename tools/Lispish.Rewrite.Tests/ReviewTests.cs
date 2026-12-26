using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public sealed class ReviewTests
{
    private const string Program =
        "(define (f aaa\n           b)\n  (map (=> x (g x #\\a #\\()) b))\n"
        + "(define (g a) \"Doc.\"\n  `(h ,a ,@(list #(1) (lambda (y) y) (=> (p q) p))))\n"
        + "(define-async (k a) (let (b (=> () a)) b))\n";

    private static string Run(string code, params Category[] categories) =>
        Rewriter.Rewrite(code, new Options(categories.ToHashSet())).Text;

    [Theory]
    [InlineData("(defn f (a) a)", "(defn f [a] a)")]
    [InlineData("(defn f \"Doc.\" (a) a)", "(defn f \"Doc.\" [a] a)")]
    [InlineData("(defn-async f (a) a)", "(defn-async f [a] a)")]
    public void RewritesTheParametersOfDefn(string before, string after) =>
        Assert.Equal(after, Run(before, Category.Params));

    [Fact]
    public void GivesTheSameWhateverOrderTheCategoriesAreRunIn()
    {
        var all = Rewriter.Rewrite(Program).Text;
        var categories = Enum.GetValues<Category>().Where(c => c != Category.Indent).ToArray();
        foreach (var order in new[] { categories, categories.Reverse().ToArray() })
            Assert.Equal(all, order.Aggregate(Program, (code, category) => Run(code, category)));
        foreach (var first in categories)
        foreach (var second in categories.Where(c => c != first))
            Assert.Equal(Run(Program, first, second), Run(Run(Program, first), second));
    }

    [Theory]
    [InlineData("(f [a b] \\( \\a `(~x ~@(y)) System.Byte[] String[][] List<Int32[]>)")]
    public void ReadsWhatAnEarlierRunWrote(string code)
    {
        var result = Rewriter.Rewrite(code);
        Assert.Equal(code, result.Text);
        Assert.Empty(result.Notes);
    }

    [Theory]
    [InlineData("""x = "`car`, not `first`";""")]
    [InlineData("""x = "`car`, not `first` here";""")]
    [InlineData("""x = "(car x) is `(a ,b), or so";""")]
    public void LeavesProseWithBackquotes(string code)
    {
        var result = CSharpFile.Rewrite(code);
        Assert.Equal(code, result.Text);
        Assert.Contains(result.Notes, n => n.Message.Contains("prose"));
    }

    [Fact]
    public void ReportsALiteralLeftAsCommonLispByGuess()
    {
        var result = CSharpFile.Rewrite("""x = "(setf a #\\b)";""");
        Assert.Contains(result.Notes, n => n.Message.Contains("Common Lisp"));
    }

    [Fact]
    public void ReportsABlockLeftAsCommonLispByGuess()
    {
        var result = MarkdownFile.Rewrite("```lisp\n(setf a #\\b)\n```\n");
        Assert.Contains(result.Notes, n => n.Message.Contains("Common Lisp"));
    }

    [Theory]
    [InlineData("`(x,y)", "`(x ~y)")]
    [InlineData("`(x,@y)", "`(x ~@y)")]
    [InlineData("``(x,,y)", "``(x ~~y)")]
    public void KeepsAnUnquoteApartFromWhatIsBefore(string before, string after) =>
        Assert.Equal(after, Rewriter.Rewrite(before).Text);

    [Fact]
    public void GoesOnPastAStrayBracketInASession() =>
        Assert.Equal("```repl\nlispish> (define a 1))\nlispish> (def b 2)\n```\n",
            MarkdownFile.Rewrite("```repl\nlispish> (define a 1))\nlispish> (define b 2)\n```\n").Text);

    [Theory]
    [InlineData("(define (f a) \"Doc.\" a)\r\n", "(defn f\r\n  \"Doc.\"\r\n  [a] a)\r\n")]
    [InlineData("(define (f a) ; n\r\n  \"Doc.\"\r\n  a)\r\n", "(defn f\r\n  \"Doc.\"\r\n  [a] ; n\r\n  a)\r\n")]
    public void BreaksLinesAsTheFileDoes(string before, string after) =>
        Assert.Equal(after, Rewriter.Rewrite(before).Text);

    [Fact]
    public void BreaksLinesAsThePageDoes() =>
        Assert.Equal("```lisp\r\n(defn f\r\n  \"Doc.\"\r\n  [a] a)\r\n```\r\n",
            MarkdownFile.Rewrite("```lisp\r\n(define (f a) \"Doc.\" a)\r\n```\r\n").Text);

    [Fact]
    public void BreaksLinesAsTheCSharpFileDoes() =>
        Assert.Equal("x = @\"(defn f\r\n  \"\"Doc.\"\"\r\n  [a] a)\";\r\n",
            CSharpFile.Rewrite("x = @\"(define (f a) \"\"Doc.\"\" a)\";\r\n").Text);

    [Fact]
    public void RefusesAFileOfAKindItDoesNotKnow()
    {
        var folder = Directory.CreateTempSubdirectory("rewrite").FullName;
        var path = Path.Combine(folder, "a.json");
        File.WriteAllText(path, "(define x 1)");
        Assert.Equal(2, Command.Run(["rewrite", path], new StringWriter()));
        Assert.Equal("(define x 1)", File.ReadAllText(path));
        Directory.Delete(folder, recursive: true);
    }
}
