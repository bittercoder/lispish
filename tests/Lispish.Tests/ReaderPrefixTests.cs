using Lispish;

namespace Lispish.Tests;

public class ReaderPrefixTests
{
    [Theory]
    [InlineData("~x", "(unquote x)")]
    [InlineData("~@x", "(unquote-splicing x)")]
    [InlineData("@x", "(deref x)")]
    [InlineData("@@x", "(deref (deref x))")]
    [InlineData("@(f x)", "(deref (f x))")]
    [InlineData("`(a ~b ~@c)", "`(a ,b ,@c)")]
    [InlineData("[~x@y]", "#((unquote x@y))")]
    [InlineData("a~b", "a~b")]
    [InlineData("a@b.c", "a@b.c")]
    public void APrefixIsSpecialOnlyAtTheStartOfAToken(string text, string read) =>
        Assert.Equal(Parser.Parse(read), Parser.Parse(text));

    [Fact]
    public void AnAtomIsDereffedAndATildeUnquotes()
    {
        using var evaluator = new Evaluator();
        var result = evaluator.EvalAll("(define a (atom 2)) (defmacro twice (x) `(+ ~x ~x)) (twice @a)");

        Assert.Equal("4", result.ToSyntax());
    }
}
