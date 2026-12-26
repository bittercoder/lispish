using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class CSharpTests
{
    [Theory]
    [InlineData("""x = "(define (f a) #\\a \"s\")";""", """x = "(defn f [a] \\a \"s\")";""")]
    [InlineData("""x = @"(define (f a) ""s"")";""", """x = @"(defn f [a] ""s"")";""")]
    [InlineData("""x = $"(let (a {n}) (f {{m}}))";""", """x = $"(let [a {n}] (f {{m}}))";""")]
    [InlineData("""x = $"(define {name} {value})";""", """x = $"(def {name} {value})";""")]
    [InlineData("""x = "#(1 2 3)";""", """x = "[1 2 3]";""")]
    [InlineData("""x = "(define (f x) \"Doc.\" x)";""", """x = "(defn f\n  \"Doc.\"\n  [x] x)";""")]
    [InlineData("""x = Run("(define x 1)", "(f \"(lambda\")");""", """x = Run("(def x 1)", "(f \"(lambda\")");""")]
    public void RewritesLiterals(string before, string after) => Assert.Equal(after, CSharpFile.Rewrite(before).Text);

    [Fact]
    public void RewritesRawLiterals()
    {
        var before = "x = \"\"\"\n    (define (f aaa\n               b) \"Doc.\"\n      b)\n    \"\"\";";
        var after = "x = \"\"\"\n    (defn f\n      \"Doc.\"\n      [aaa\n       b]\n      b)\n    \"\"\";";
        Assert.Equal(after, CSharpFile.Rewrite(before).Text);
    }

    [Fact]
    public void RewritesInterpolatedRawLiterals()
    {
        var before = "x = $$\"\"\"\n    (let (a {{n}}) (f \"{}\"))\n    \"\"\";";
        var after = "x = $$\"\"\"\n    (let [a {{n}}] (f \"{}\"))\n    \"\"\";";
        Assert.Equal(after, CSharpFile.Rewrite(before).Text);
    }

    [Theory]
    [InlineData("""x = "as in (define x 1).";""")]
    [InlineData("""x = "(define (f) ";""")]
    [InlineData("""x = $"(let {bindings} 1)";""")]
    [InlineData("""x = "(a, b)";""")]
    public void ReportsLiteralsThatItLeaves(string code)
    {
        var result = CSharpFile.Rewrite(code);
        Assert.Equal(code, result.Text);
        Assert.NotEmpty(result.Notes);
    }

    [Theory]
    [InlineData("""x = "Expected (x), got y";""")]
    [InlineData("""x = "a, b";""")]
    public void SaysNothingOfOtherLiterals(string code)
    {
        var result = CSharpFile.Rewrite(code);
        Assert.Equal(code, result.Text);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void TreatsCommonLispLiteralsAsSuch() =>
        Assert.Equal("""x = "(defun f (x) #\\a)";""", CSharpFile.Rewrite("""x = "(defun f (x) #\\a)";""").Text);
}
