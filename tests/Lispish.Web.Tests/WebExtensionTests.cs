namespace Lispish.Web.Tests;

public class WebExtensionTests
{
    private const string CountsStarts = "(define starts (atom 0))\n(configure-services (lambda (s) (swap! starts inc)))";

    [Fact]
    public async Task AnyEvaluatorCanBeGivenTheWebForms()
    {
        using var evaluator = new Evaluator();
        evaluator.Use(new LispishWebExtension());
        evaluator.EvalAll(CountsStarts);

        await using var server = await LispishWeb.Start(evaluator);

        Assert.Equal("1", evaluator.EvalAll("(deref starts)").ToSyntax());
    }

    [Fact]
    public async Task TheHooksOfOneEvaluatorAreNotAnothers()
    {
        using var one = LispishWeb.NewEvaluator();
        using var other = LispishWeb.NewEvaluator();
        one.EvalAll(CountsStarts);
        other.EvalAll(CountsStarts);

        await using var server = await LispishWeb.Start(one);

        Assert.Equal(("1", "0"), (one.EvalAll("(deref starts)").ToSyntax(), other.EvalAll("(deref starts)").ToSyntax()));
    }
}
