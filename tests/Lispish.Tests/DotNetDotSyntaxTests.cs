using Lispish;

namespace Lispish.Tests;

// Type.Member is sugar for Type:Member, for people used to .NET. It is only used where nothing is bound to the name.
public class DotNetDotSyntaxTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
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
    [InlineData("(def f System.Math.Max) (f 1 2)", "2")]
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
        Assert.Equal("5", Eval("(def System.Math.PI 5) System.Math.PI"));
        Assert.Equal("8", Eval("(defn f [System.Math.Max] (System.Math.Max 3)) (f (fn [x] (+ x 5)))"));
    }

    [Fact]
    public void ALocalNamedLikeTheFirstPartIsTheRootInsteadOfTheType() =>
        Assert.Equal("3", Eval("(let [System \"abc\"] System.Length)"));

    [Fact]
    public void ANameThatIsNoTypeStaysUnbound() =>
        Assert.StartsWith("Unbound", Fails("No.Such.Thing"));

    [Fact]
    public void AMissingMemberIsReportedAsWithTheColon() =>
        Assert.Equal("System.Math has no public static member named Nope", Fails("System.Math.Nope"));

    // Chains: what follows a static member, or a variable, is read with .Member, one after another.
    [Theory]
    [InlineData("System.Environment.CurrentDirectory.Length", "(.Length System.Environment:CurrentDirectory)")]
    [InlineData("System.Environment.CurrentDirectory.Length.ToString", "(.ToString (.Length System.Environment:CurrentDirectory))")]
    [InlineData("(System.Environment.CurrentDirectory.Replace \"/\" \"|\")", "(.Replace System.Environment:CurrentDirectory \"/\" \"|\")")]
    [InlineData("System.String.Empty.Length", "0")]
    public void ASymbolAfterAStaticMemberIsAChainOfMembers(string dotted, string expected) =>
        Assert.Equal(Eval(expected), Eval(dotted));

    [Theory]
    [InlineData("(def s \"abc\") s.Length", "3")]
    [InlineData("(let [s \"abc\"] (s.ToUpper))", "\"ABC\"")]
    [InlineData("(let [s \"abc\"] s.Length.ToString)", "\"3\"")]
    [InlineData("(let [s \"abc\"] (s.Substring 1 1))", "\"b\"")]
    [InlineData("(def b (new System.Text.StringBuilder \"ab\")) b.Length", "2")]
    public void AVariableCanBeTheRootOfAChain(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void NilInTheMiddleOfAChainSaysWhere() =>
        Assert.StartsWith(".Length was read from nil in s.Length",
            Fails("(let [s nil] s.Length)"));

    [Theory]
    [InlineData("(let [s nil] s?.Length)", "nil")]
    [InlineData("(let [s \"abc\"] s?.Length)", "3")]
    [InlineData("(let [s nil] s?.Length.ToString)", "nil")]
    [InlineData("(let [s \"abc\"] s?.Length.ToString)", "\"3\"")]
    [InlineData("Lispish.Tests.StaticFixture.Nothing?.Length", "nil")]
    [InlineData("System.String.Empty?.Length", "0")]
    [InlineData("(let [s nil] (s?.Substring 1))", "nil")]
    public void AQuestionDotPassesNilAlongTheRestOfTheChain(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void ArgumentsAreNotEvaluatedWhenTheChainStopped() =>
        Assert.Equal("0", Eval("(let [s nil n 0] (s?.Substring (do (set! n 1) 0)) n)"));

    [Fact]
    public void WithoutAQuestionNilStillFailsAfterAStaticMember() =>
        Assert.StartsWith(".Length was read from nil in Lispish.Tests.StaticFixture.Nothing.Length",
            Fails("Lispish.Tests.StaticFixture.Nothing.Length"));

    [Theory]
    [InlineData("?Lispish.Tests.StaticFixture.Nothing.Length", "nil")]
    [InlineData("(let [s nil] ?s.Length.ToString)", "nil")]
    [InlineData("(let [s \"abc\"] ?s.Length.ToString)", "\"3\"")]
    [InlineData("?System.Environment.CurrentDirectory.Length.ToString.Length", "System.Environment.CurrentDirectory.Length.ToString.Length")]
    public void ALeadingQuestionMarkPassesNilAlongEveryLink(string source, string expected) =>
        Assert.Equal(Eval(expected), Eval(source));

    [Fact]
    public void SetWritesThroughAChain() =>
        Assert.Equal("5", Eval("(def h (new Lispish.Tests.DotChainHolder)) (set! h.Inner.Number 5) h.Inner.Number"));

    [Fact]
    public void SetWritesThroughAStaticRootChain() =>
        Assert.Equal("4", Eval("(set! Lispish.Tests.DotHolder.Current.Number 4) Lispish.Tests.DotHolder.Current.Number"));

    [Fact]
    public void SetThroughANilIsNothingWhenAQuestionDotSaysSo() =>
        Assert.Equal("0", Eval("(let [h nil n 0] (set! h?.Number (do (set! n 1) 1)) n)"));

    [Fact]
    public void SetThroughANilFailsWithoutAQuestionDot() =>
        Assert.StartsWith(".Number was read from nil", Fails("(let [h nil] (set! h.Number 1))"));

    [Fact]
    public void SetCannotChangeACopyOfAStruct() =>
        Assert.StartsWith(".X cannot be set on a copy of a struct",
            Fails("(def h (new Lispish.Tests.Holder)) (set! h.Where.X 1)"));

    [Fact]
    public void AddAndRemoveWorkThroughAChain() =>
        Assert.Equal("1", Eval(
            "(def count 0) (defn hear [n] (set! count (+ count n))) (def h (new Lispish.Tests.DotChainHolder)) "
            + "(add! h.Inner.Fired hear) (h.Inner.Fire 1) (remove! h.Inner.Fired hear) (h.Inner.Fire 5) count"));

    // The examples of site/dotnet.md.
    [Theory]
    [InlineData("(def text \"lispish\") text.Length", "7")]
    [InlineData("(def text \"lispish\") (text.Substring 0 4)", "\"lisp\"")]
    [InlineData("(def text \"lispish\") (text.ToUpper.Substring 4)", "\"ISH\"")]
    [InlineData("(let [text nil] text?.Length)", "nil")]
    [InlineData("(let [text nil] ?text.Substring.Length)", "nil")]
    [InlineData("(let [text \"lispish\"] ?text.Length.ToString)", "\"7\"")]
    [InlineData("(let [s nil] ($ \"{s?.Length}\"))", "\"\"")]
    [InlineData("(let [s \"abc\"] ($ \"{s.Length} {?s.ToUpper}\"))", "\"3 ABC\"")]
    public void TheDocumentedExamplesGiveWhatIsDocumented(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    // The colon form takes a ? before it, and a chain after the member, as the dot form does.
    [Theory]
    [InlineData("(?System.Math:Asinh 32)", "(System.Math:Asinh 32)")]
    [InlineData("?System.Math:PI", "System.Math:PI")]
    [InlineData("System.Environment:CurrentDirectory.Length", "(.Length System.Environment:CurrentDirectory)")]
    [InlineData("?System.Environment:CurrentDirectory.Length", "(.Length System.Environment:CurrentDirectory)")]
    [InlineData("System.Environment:CurrentDirectory?.Length", "(.Length System.Environment:CurrentDirectory)")]
    [InlineData("(System.Environment:CurrentDirectory.Replace \"/\" \"|\")", "(.Replace System.Environment:CurrentDirectory \"/\" \"|\")")]
    [InlineData("System.String:Empty.Length", "0")]
    [InlineData("Lispish.Tests.StaticFixture:Nothing?.Length", "nil")]
    [InlineData("?Lispish.Tests.StaticFixture:Nothing.Length", "nil")]
    [InlineData("(?System.Math:Max 3 7)", "7")]
    public void TheColonFormTakesAQuestionMarkAndAChain(string source, string expected) =>
        Assert.Equal(Eval(expected), Eval(source));

    [Fact]
    public void ANilInAColonChainIsStillAnErrorWithoutAQuestionMark() =>
        Assert.StartsWith(".Length was read from nil", Fails("Lispish.Tests.StaticFixture:Nothing.Length"));

    [Fact]
    public void SetWorksThroughAColonChain() =>
        Assert.Equal("6", Eval("(set! Lispish.Tests.DotHolder:Other.Number 6) Lispish.Tests.DotHolder:Other.Number"));

    [Fact]
    public void AnUnknownTypeBehindAQuestionMarkIsStillReportedByName() =>
        Assert.Equal("Unknown .NET type: No.Such", Fails("?No.Such:Thing"));

    [Fact]
    public void QuotingLeavesTheNameAlone() => Assert.Equal("System.Math.PI", Eval("'System.Math.PI"));

    [Fact]
    public void SetWritesAStaticMember() =>
        Assert.Equal("7", Eval("(set! Lispish.Tests.DotHolder.Shared 7) Lispish.Tests.DotHolder.Shared"));

    [Fact]
    public void AddAndRemoveChangeAStaticEvent() =>
        Assert.Equal("1", Eval(
            "(def count 0) (defn hear [n] (set! count (+ count n))) "
            + "(add! Lispish.Tests.DotHolder.Shouted hear) (Lispish.Tests.DotHolder.Shout 1) "
            + "(remove! Lispish.Tests.DotHolder.Shouted hear) (Lispish.Tests.DotHolder.Shout 5) count"));
}

public sealed class DotInner
{
    public int Number { get; set; }
    public event Action<int>? Fired;
    public void Fire(int n) => Fired?.Invoke(n);
}

public sealed class DotChainHolder
{
    public DotInner Inner { get; } = new();
    public int Number { get; set; }
}

public static class DotHolder
{
    public static DotInner Current { get; } = new();
    public static DotInner Other { get; } = new();
    public static int Shared { get; set; }
    public static event Action<int>? Shouted;
    public static void Shout(int n) => Shouted?.Invoke(n);
}
