using Lispish;

namespace Lispish.Tests;

// Calls, reads and operators that go by what was kept of a type must give what reflection would.
public class DotNetReflectionCacheTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Fact]
    public void AnOperatorOnOtherTypesIsLookedUpAgain() => Assert.Equal("(\"2020-01-02\" \"3\" \"1.5\")", Eval("""
        (define (show x) (.ToString x))
        (list (.ToString (.AddDays (+ (System.DateTime:Parse "2020-01-01") System.TimeSpan:Zero) 1) "yyyy-MM-dd")
              (show (+ (System.Numerics.BigInteger:Parse "1") (System.Numerics.BigInteger:Parse "2")))
              (show (+ (System.Decimal:Parse "1") (System.Decimal:Parse "0.5"))))
        """));

    [Fact]
    public void ARepeatedOperatorGivesTheSameAnswer() => Assert.Equal("(true true true)", Eval("""
        (define a (System.TimeSpan:FromSeconds 1))
        (define b (System.TimeSpan:FromSeconds 2))
        (map (lambda (_) (= (.TotalSeconds (+ a b)) 3)) (list 1 2 3))
        """));

    [Fact]
    public void AListIsMadeIntoACollectionEachTime() => Assert.Equal("(3 2)", Eval("""
        (list (.Count (new System.Collections.Generic.List<int> (list 1 2 3)))
              (.Count (new System.Collections.Generic.List<int> (list 1 2))))
        """));

    [Fact]
    public void AStaticPropertyIsReadEachTime() => Assert.Equal("(true true)", Eval("""
        (list (= System.String:Empty "") (= (.Length System.String:Empty) 0))
        """));

    [Fact]
    public void AnErrorInAPropertyIsStillReported()
    {
        var error = Assert.Throws<EvalException>(() => Eval("""(.Host (new System.Uri "/a" System.UriKind:Relative))"""));
        Assert.Contains("Host", error.Message);
    }

    [Fact]
    public void AMethodThatThrowsIsStillReported()
    {
        var error = Assert.Throws<EvalException>(() => Eval("(System.Int32:Parse \"x\")"));
        Assert.Contains("Parse failed", error.Message);
    }

    [Fact]
    public void ATypeThatIsNotThereIsLookedForAgain() => Assert.Equal("(false false)", Eval("""
        (list (System.Type:GetType "No.Such.Thing") (System.Type:GetType "No.Such.Thing"))
        """).Replace("nil", "false"));
}
