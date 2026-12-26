namespace Lispish.Extension.Tests;

/// <summary>
/// What an extension's author references is Lispish.Abstractions, and the extensions of Lispish.Extension.Example are
/// built against that alone.
/// </summary>
public class AbstractionsTests
{
    [Fact]
    public void AnExtensionBuiltAgainstAbstractionsRefersToNothingElseOfLispish()
    {
        var references = typeof(Greetings).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name!).Where(name => name.StartsWith("Lispish", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(["Lispish.Abstractions"], references);
    }

    [Fact]
    public void AbstractionsRefersToNothingOfTheEvaluator() =>
        Assert.DoesNotContain(typeof(SExprBase).Assembly.GetReferencedAssemblies(), a => a.Name is "Lispish");

    // A host, or an extension, that was compiled when the types were in Lispish looks for them there.
    [Fact]
    public void EveryPublicTypeOfAbstractionsIsForwardedByLispish()
    {
        var forwarded = typeof(Evaluator).Assembly.GetForwardedTypes();

        Assert.Empty(typeof(SExprBase).Assembly.GetExportedTypes().Where(t => !t.IsNested).Except(forwarded));
    }

    [Theory]
    [InlineData("nil", false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("0", true)]
    [InlineData("'()", true)]
    public void AValueSaysWhetherItIsTrue(string code, bool expected)
    {
        using var evaluator = new Evaluator();

        Assert.Equal(expected, evaluator.EvalAll(code).IsTruthy);
    }

    [Theory]
    [InlineData("(lambda (x) x)", true)]
    [InlineData("first", true)]
    [InlineData("shout", true)]
    [InlineData(":a", false)]
    [InlineData("\"f\"", false)]
    public void AHostSaysWhetherAValueCanBeCalled(string code, bool expected)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defgeneric shout (x))");
        var value = evaluator.EvalAll(code);
        LispishHost host = evaluator;

        Assert.Equal(expected, host.IsFunction(value));
    }

    [Fact]
    public void AHostGivesTheDotNetValueOfAValue()
    {
        using var evaluator = new Evaluator();
        LispishHost host = evaluator;

        Assert.Equal(1L, host.ToDotNet(evaluator.EvalAll("1")));
        Assert.Equal("a", host.ToDotNet(evaluator.EvalAll("\"a\"")));
        Assert.Null(host.ToDotNet(NilValue.Instance));
        Assert.IsType<System.Text.StringBuilder>(host.ToDotNet(evaluator.EvalAll("(new System.Text.StringBuilder)")));
        var list = evaluator.EvalAll("'(1 2)");
        Assert.Same(list, host.ToDotNet(list));
    }
}
