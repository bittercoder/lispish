using Lispish;

namespace Lispish.Tests;

// Type.Member is sugar for Type:Member, for people used to .NET. It is only used where nothing is bound to the name.
public class DotNetDotSyntaxTests
{
    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static string Fails(string source) =>
        Assert.Throws<EvalException>(() => Eval(source)).Detail;

    [Theory]
    [InlineData("(System.Math.Max 3 7)", "7")]
    [InlineData("System.Math.PI", "3.141592653589793")]
    [InlineData("System.Int32.MaxValue", "2147483647")]
    [InlineData("(+ 1 System.Int32.MaxValue)", "2147483648")]
    [InlineData("(System.String.Join \",\" (list \"a\" \"b\"))", "\"a,b\"")]
    [InlineData("(define f System.Math.Max) (f 1 2)", "2")]
    [InlineData("(map System.Math.Abs (list -1 2))", "(1 2)")]
    public void ADotStandsForTheColon(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(System.Math.Max 3 7)", "(System.Math:Max 3 7)")]
    public void BothWaysGiveTheSameAnswer(string dotted, string coloned) =>
        Assert.Equal(Eval(coloned), Eval(dotted));

    [Fact]
    public void ANestedTypeIsFoundByTheLongestPrefix() =>
        Assert.Equal("true", Eval("(= System.Environment.SpecialFolder.Desktop System.Environment.SpecialFolder:Desktop)"));

    [Fact]
    public void AGenericTypeKeepsItsDotsInside() =>
        Assert.Equal("true", Eval("(= System.Collections.Generic.EqualityComparer<System.String>.Default System.Collections.Generic.EqualityComparer<System.String>:Default)"));

    [Fact]
    public void AnAliasCanStandForTheType() =>
        Assert.Equal("7", Eval("(import System.Math :as M) (M.Max 3 7)"));

    [Fact]
    public void AnImportedNameCanStandForTheType() =>
        Assert.Equal("3", Eval("(import (System Math)) (Math.Max 2 3)"));

    [Fact]
    public void ASymbolThatIsBoundIsNotSplit()
    {
        Assert.Equal("5", Eval("(define System.Math.PI 5) System.Math.PI"));
        Assert.Equal("8", Eval("(define (f System.Math.Max) (System.Math.Max 3)) (f (lambda (x) (+ x 5)))"));
    }

    [Fact]
    public void ALocalNamedLikeTheFirstPartHidesTheType() =>
        Assert.StartsWith("Unbound", Fails("(let (System 1) System.Math.PI)"));

    [Fact]
    public void ANameThatIsNoTypeStaysUnbound() =>
        Assert.StartsWith("Unbound", Fails("No.Such.Thing"));

    [Fact]
    public void AMissingMemberIsReportedAsWithTheColon() =>
        Assert.Equal("System.Math has no public static member named Nope", Fails("System.Math.Nope"));

    [Fact]
    public void QuotingLeavesTheNameAlone() => Assert.Equal("System.Math.PI", Eval("'System.Math.PI"));

    [Fact]
    public void SetWritesAStaticMember() =>
        Assert.Equal("7", Eval("(set! Lispish.Tests.DotHolder.Shared 7) Lispish.Tests.DotHolder.Shared"));

    [Fact]
    public void AddAndRemoveChangeAStaticEvent() =>
        Assert.Equal("1", Eval(
            "(define count 0) (define (hear n) (set! count (+ count n))) "
            + "(add! Lispish.Tests.DotHolder.Shouted hear) (Lispish.Tests.DotHolder.Shout 1) "
            + "(remove! Lispish.Tests.DotHolder.Shouted hear) (Lispish.Tests.DotHolder.Shout 5) count"));
}

public static class DotHolder
{
    public static int Shared { get; set; }
    public static event Action<int>? Shouted;
    public static void Shout(int n) => Shouted?.Invoke(n);
}
