using Lispish;

namespace Lispish.Tests;

public class DotNetQueryOptionTests
{
    private const string Sample = "Lispish.Tests.Sample";

    private static string[] Items(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return [.. ((List)result).Select(x => x.ToSyntax())];
    }

    [Theory]
    [InlineData($"(namespaces {Sample} :recursive", "")]
    [InlineData($"(types {Sample}", "")]
    [InlineData("(reflect System.Math", "")]
    public void SkipAndLimitTakeASliceOfTheResults(string query, string end)
    {
        var all = Items(query + end + ")");
        Assert.Equal(all.Take(2), Items(query + " :limit 2)"));
        Assert.Equal(all.Skip(1).Take(2), Items(query + " :skip 1 :limit 2)"));
        Assert.Equal(all.Skip(2), Items(query + " :skip 2)"));
        Assert.Empty(Items(query + " :limit 0)"));
        Assert.Empty(Items(query + " :skip 100000)"));
    }

    [Theory] // matching ignores case, and looks at the name of a type or member but all of a namespace's
    [InlineData($"(namespaces {Sample} :recursive :match \"DEEP\")", 2)]
    [InlineData($"(types {Sample} :recursive :match \"bot\")", 1)]
    [InlineData($"(types {Sample} :recursive :match \"Sample\")", 0)]
    [InlineData("(reflect System.Math :match \"sqrt\")", 2)] // Sqrt and ReciprocalSqrtEstimate
    public void MatchKeepsNamesContainingText(string source, int count) =>
        Assert.InRange(Items(source).Length, count, count == 2 ? 3 : count);

    [Fact]
    public void MatchAppliesBeforeSkipAndLimit() => Assert.Equal(
        [$"#<class {Sample}.Deep.Down.Bottom>"], Items($"(types {Sample} :recursive :limit 1 :match \"bottom\")"));

    [Fact]
    public void OptionValuesAreEvaluated() =>
        Assert.Equal(2, Items($"(define n 2) (types {Sample} :limit n)").Length);

    [Fact]
    public void ReflectTakesScopeAndOptionsTogether() => Assert.Equal(
        ["#<instance property Size System.Int32>"], Items("(reflect Lispish.Tests.ReflectSample :instance :match \"size\")"));

    [Theory]
    [InlineData("(types System :limit -1)", "types: :limit expects a count of zero or more")]
    [InlineData("(types System :skip \"1\")", "types: :skip expects a count of zero or more")]
    [InlineData("(types System :limit)", "types: :limit needs a value")]
    [InlineData("(types System :match 1)", "types: :match expects a string")]
    [InlineData("(reflect System.Math :recursive)", "reflect: unknown option :recursive")]
    public void Errors(string source, string message)
    {
        var error = Assert.Throws<EvalException>(() => Items(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }
}
