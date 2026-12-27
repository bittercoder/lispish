using Lispish;

namespace Lispish.Tests;

public class CommaTests
{
    private static string Eval(string text)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(text).ToSyntax();
    }

    [Theory]
    [InlineData("[1, 2, 3,]", "[1 2 3]")]
    [InlineData("(a, b)", "(a b)")]
    [InlineData(",a,", "a")]
    [InlineData("{:a 1, :b 2}", "{:a 1 :b 2}")]
    [InlineData("#{1,2}", "#{1 2}")]
    [InlineData("',a", "'a")]
    [InlineData("`(a ,b)", "`(a b)")]
    public void ACommaIsWhitespace(string written, string read) =>
        Assert.Equal(Parser.Parse(read), Parser.Parse(written));

    [Theory]
    [InlineData("Dictionary<String,Int32>")]
    [InlineData("Int32[,]")]
    [InlineData("List<Dictionary<String,Int32>>")]
    public void ATypeNameKeepsItsCommas(string name) => Assert.Equal(new Symbol(name), Parser.Parse(name));

    [Fact]
    public void ACharacterCanBeAComma() => Assert.Equal("[\\, \\a]", Eval("[\\,, \\a]"));

    [Fact]
    public void TildeUnquotes() => Assert.Equal("(a 2 3 4)", Eval("`(a, ~(+ 1 1), ~@[3 4])"));

    [Fact]
    public void CommonLispStillUnquotesWithACommaAndReadsHashParenthesesAsAVector() =>
        Assert.Equal("[1 2 3 4]", Eval("(require lispish.common-lisp)\n(def v `#(1 ,(+ 1 1) ,@[3 4]))\nv"));

    [Theory]
    [InlineData("'~x", "~x")]
    [InlineData("'~@x", "~@x")]
    [InlineData("'(a ~x ~@y)", "(a ~x ~@y)")]
    [InlineData("'(unquote @x)", "~(deref x)")]
    [InlineData("''~(a)", "'~(a)")]
    public void AnUnquoteIsPrintedWithATilde(string source, string printed)
    {
        Assert.Equal(printed, Eval(source));
        Assert.Equal(Parser.Parse(source), Parser.Parse(Parser.Parse(source).ToSyntax()));
    }

    [Theory]
    [InlineData("(def v `(a ,(5)))", "(def v `(a ,5))")]
    [InlineData("(def v `(a ,@(5)))", "(def v `(a ,@5))")]
    public void AFixInCommonLispCodeUnquotesWithACommaThere(string source, string corrected)
    {
        const string require = "(require lispish.common-lisp)\n";
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(require + source));

        var fix = Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal(require + corrected, Fix.Apply(require + source, fix.Edits));
    }

    [Theory]
    [InlineData("{:a ~x}", "{:a ,x}")]
    [InlineData("#{~@y}", "#{,@y}")]
    [InlineData("[{~k (~a)} #{~b}]", "[{,k (,a)} #{,b}]")]
    public void CodeInMapsAndSetsIsWrittenWithCommasForCommonLisp(string code, string written) =>
        Assert.Equal(written, FixEdits.Write(Parser.Parse(code), Readers.CommonLisp));
}
