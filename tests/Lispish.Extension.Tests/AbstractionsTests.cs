using System.Reflection;

namespace Lispish.Extension.Tests;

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

    // A member added to a value type would break a class derived from it outside Lispish, so none can be.
    [Fact]
    public void OnlyLispishCanSayWhatKindsOfValueThereAre()
    {
        var values = typeof(SExprBase).Assembly.GetExportedTypes().Where(typeof(SExprBase).IsAssignableFrom).ToList();

        Assert.All(values, type => Assert.True(type.IsSealed || type.IsAbstract, $"{type.Name} is not sealed"));
        Assert.Contains(
            typeof(SExprBase).GetProperties(BindingFlags.Instance | BindingFlags.NonPublic),
            property => property.GetMethod is { IsAbstract: true, IsAssembly: true });
    }

    // A parameter's default is compiled into the caller, and one added after it changes the method it calls.
    [Fact]
    public void NoPublicMemberHasAnOptionalParameter()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
            | BindingFlags.DeclaredOnly;
        var optional = typeof(SExprBase).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetConstructors(all).Cast<MethodBase>().Concat(type.GetMethods(all)))
            .Where(method => method.GetParameters().Any(parameter => parameter.IsOptional))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}");

        Assert.Empty(optional);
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
    [InlineData(":a", true)]
    [InlineData("{:a 1}", true)]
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
