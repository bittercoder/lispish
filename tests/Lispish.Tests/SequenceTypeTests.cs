namespace Lispish.Tests;

public class SequenceTypeTests
{
    [Theory]
    [InlineData("(type-of (map inc (list 1)))", "LazySeq")]
    [InlineData("(type-of (rest [1 2]))", "Seq")]
    [InlineData("(type-of (cons 0 (map inc (list 1))))", "Seq")]
    [InlineData("(type-of (rest (list 1 2)))", "List")]
    public void TypeOfSaysListOnlyOfAList(string code, string expected)
    {
        using var evaluator = new Evaluator();
        Assert.Equal(expected, evaluator.EvalAll(code).ToSyntax());
    }
}
