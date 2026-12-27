using Lispish;

namespace Lispish.Tests;

public class SquareVectorTests
{
    private static string Eval(string text)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(text).ToSyntax();
    }

    [Theory]
    [InlineData("[1 2 3]")]
    [InlineData("[]")]
    [InlineData("[a [b c] {:d [e]}]")]
    public void SquareBracketsReadAsTheSameVectorAsHashParentheses(string text) =>
        Assert.Equal(Readers.CommonLisp.ReadOne(text.Replace("[", "#(").Replace("]", ")")), Parser.Parse(text));

    [Fact]
    public void TheItemsAreEvaluated() => Assert.Equal("[1 3]", Eval("(def x 1) [x (+ x 2)]"));

    [Fact]
    public void AVectorStartsAtItsBracket()
    {
        var vector = (VectorValue)Parser.ParseAll("\n  [a]")[0];

        Assert.Equal((2, 3), (vector.Position.Line, vector.Position.Column));
        Assert.Equal(4, vector.Items[0].Position.Column);
    }

    [Theory]
    [InlineData("System.Byte[]")]
    [InlineData("String[][]")]
    [InlineData("Int32[,]")]
    [InlineData("List<Int32[]>")]
    [InlineData("List<Int32[,]>")]
    [InlineData("Dictionary<String,Int32[]>")]
    [InlineData("Dictionary<Int32[],String>")]
    [InlineData("Dictionary<String,Int32>[]")]
    public void AnArraySuffixIsPartOfTheNameItFollows(string name) =>
        Assert.Equal(new Symbol(name), Parser.Parse(name));

    [Theory]
    [InlineData("[x]", "[x]")]
    [InlineData("[a b]", "[a b]")]
    [InlineData("(a[b])", "(a [b])")]
    [InlineData("[System.Byte[] x[]]", "[System.Byte[] x[]]")]
    [InlineData("\\[", "\\[")]
    public void ASquareBracketOtherwiseEndsAToken(string text, string read) =>
        Assert.Equal(read, Parser.Parse(text).ToSyntax());
}
