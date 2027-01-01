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

    [Theory]
    [InlineData("(conj (map inc (list 1)) 0)")]
    [InlineData("(cons 0 (map inc (list 1)))")]
    public void What_is_added_to_a_lazy_sequence_is_not_lazy(string code)
    {
        using var evaluator = new Evaluator();
        Assert.Equal("(Seq Number)", evaluator.EvalAll($"(:type (infer {code}))").ToSyntax());
    }

    [Fact]
    public void A_lazy_sequence_is_completed_as_any_sequence_is()
    {
        using var evaluator = new Evaluator();
        const string source = "(let [xs (map inc [1])] (xs.GetEnum";

        var found = new Completer(evaluator).Complete(source, source.Length);

        Assert.Contains("GetEnumerator", found.Items);
    }
}
