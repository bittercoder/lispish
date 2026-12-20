using Lispish;

namespace Lispish.Tests;

public class DotNetNamespaceTests
{
    private static SExprBase Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result;
    }

    private static string[] Items(string source) => [.. ((List)Eval(source)).Select(x => x.ToSyntax())];

    [Fact]
    public void ListsTopLevelNamespaces()
    {
        var names = Items("(namespaces)");
        Assert.Contains("System", names);
        Assert.Contains("Microsoft", names);
        Assert.DoesNotContain(names, n => n.Contains('.'));
        Assert.Equal(names.Order(StringComparer.Ordinal), names);
    }

    [Fact]
    public void ListsChildrenOfANamespace() => Assert.Equal(
        ["Lispish.Tests.Sample.Deep", "Lispish.Tests.Sample.Other"], Items("(namespaces Lispish.Tests.Sample)"));

    [Fact]
    public void ListsDescendantsWhenRecursive() => Assert.Equal(
        ["Lispish.Tests.Sample.Deep", "Lispish.Tests.Sample.Deep.Down", "Lispish.Tests.Sample.Other"],
        Items("(namespaces Lispish.Tests.Sample :recursive)"));

    [Fact]
    public void ListsTypesInANamespace() => Assert.Equal(
        [
            "#<class Lispish.Tests.Sample.Box<>>",
            "#<delegate Lispish.Tests.Sample.Callback>",
            "#<enum Lispish.Tests.Sample.Colour>",
            "#<interface Lispish.Tests.Sample.IShape>",
            "#<struct Lispish.Tests.Sample.Point>"
        ],
        Items("(types Lispish.Tests.Sample)"));

    [Fact]
    public void ListsTypesInChildNamespacesWhenRecursive() =>
        Assert.Contains("#<class Lispish.Tests.Sample.Deep.Down.Bottom>", Items("(types Lispish.Tests.Sample :recursive)"));

    [Theory]
    [InlineData("(dotnet-type-name t)", "Colour")]
    [InlineData("(dotnet-type-namespace t)", "Lispish.Tests.Sample")]
    [InlineData("(dotnet-type-kind t)", ":enum")]
    [InlineData("(dotnet-type? t)", "true")]
    public void TypesAreRecords(string source, string expected) => Assert.Equal(
        expected,
        Eval($"""
            (define t (first (filter (lambda (t) (= (dotnet-type-kind t) :enum)) (types Lispish.Tests.Sample))))
            {source}
            """).ToSyntax());

    [Fact]
    public void ANamespaceCanBeAnExpression() => Assert.Equal(
        ["#<class Lispish.Tests.Sample.Other.Thing>"],
        Items("(types (first (rest (namespaces Lispish.Tests.Sample))))"));

    [Theory]
    [InlineData("(types No.Such)", "Unknown .NET namespace: No.Such")]
    [InlineData("(namespaces No.Such)", "Unknown .NET namespace: No.Such")]
    [InlineData("(types)", "types expects (types namespace option...)")]
    [InlineData("(types \"System\")", "types expects (types namespace option...)")]
    [InlineData("(namespaces :nope)", "namespaces: unknown option :nope")]
    public void Errors(string source, string message)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }
}
