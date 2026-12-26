using Lispish;

namespace Lispish.Tests;

public class NewSyntaxInTemplateTests
{
    [Theory]
    [InlineData(@"{[(+ 1 2) 4]}", "#(3 4)")]
    [InlineData(@"{@a}", "1")]
    [InlineData(@"{@(identity a)}", "1")]
    [InlineData(@"{\\}}|{\\space}|", "}| |")]
    public void TheNewerSyntaxReadsInTheBracesOfATemplate(string template, string text)
    {
        using var evaluator = new Evaluator();

        var result = evaluator.EvalAll($"(define a (atom 1)) ($ \"{template}\")");

        Assert.Equal(text, ((StringValue)result).Value);
    }
}
