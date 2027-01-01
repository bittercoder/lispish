namespace Lispish.Tests;

public class FilledSignatureHelpTests
{
    private const string Orders = "(defrecord Order [(id :type Integer)])\n(defn f [(xs :type (List Order))]\n  ";

    private static SignatureLine? At(string source)
    {
        var cursor = source.IndexOf('|');
        using var evaluator = new Evaluator();
        return new SignatureHelper(evaluator).At(source.Remove(cursor, 1), cursor);
    }

    [Theory]
    [InlineData("(->> xs (map |")]
    [InlineData("(->> xs (map |)))")]
    [InlineData("(map | xs))")]
    public void TypeVariablesAreWhatTheOtherArgumentsSettle(string call)
    {
        var line = At(Orders + call)!;

        Assert.Contains("f (fn [Order] R)", line.Result);
        Assert.Contains("coll (or (Seq Order) nil)", line.Result);
    }

    [Fact]
    public void TheyAreFilledInTheLineOfAProgramsFunction()
    {
        var line = At("(defn pick<A> [(xs :type (List A)) (x :type A)] x)\n(pick (list 1 2) |")!;

        Assert.Equal("(pick (xs :type (List Integer)) (x :type Integer))", line.Label);
    }

    [Fact]
    public void TheCollectionOfATwoArgumentReduceIsNotItsStart()
    {
        var line = At(Orders + "(reduce (fn [acc o] acc) xs|")!;

        Assert.DoesNotContain("(fn [(List Order)", line.Result);
    }

    [Fact]
    public void AKeywordArgumentSettlesTheTypeOfItsOwnParameter()
    {
        var line = At("(defn g<A> [&key (a :type A) (b :type A)] a)\n(g :a 1 |")!;

        Assert.Contains("Integer", line.Label);
        Assert.DoesNotContain("Keyword", line.Label);
    }

    [Fact]
    public void AThreadedValueCountsWhenOverloadsAreOrdered() =>
        Assert.Contains(":double", At("(-> 1.5 (System.Math:Max |")!.Label, StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("(f |")]
    [InlineData("(f |))")]
    public void AParameterWithAFunctionTypeHasHelp(string call)
    {
        var line = At("(defn apply2 [(f :type (fn [Integer String] Boolean))]\n  " + call)!;

        Assert.Equal("(f Integer String)", line.Label);
        Assert.Equal("Returns Boolean.", line.Result);
    }

    [Theory]
    [InlineData("(System.Math:Max 1.5 |", "double")]
    [InlineData("(System.Math:Abs -1.5 |", "double")]
    [InlineData("(System.String:Concat true |", "Object")]
    public void OverloadsThatCanStillFitComeFirst(string source, string type) =>
        Assert.Contains($":{type}", At(source)!.Label, StringComparison.OrdinalIgnoreCase);
}
