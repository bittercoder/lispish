using Lispish;

namespace Lispish.Tests;

// The overload that a call means is kept for the shape of its arguments, so calls with other shapes must not use it.
public class DotNetOverloadCacheTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    // BitConverter.GetBytes has an overload for each type, which gives as many bytes as the type is wide. An integer is
    // a long unless it is cast.
    [Theory]
    [InlineData("1 true 1 true", "(8 1 8 1)")]
    [InlineData("1 2.5 1 2.5", "(8 8 8 8)")]
    [InlineData("2.5 (cast System.Single 2.5) 2.5", "(8 4 8)")]
    public void TheSameCallWithAnotherShapeChoosesAgain(string values, string expected) => Assert.Equal(expected,
        Eval($"(map (lambda (x) (.Length (System.BitConverter:GetBytes x))) (list {values}))"));

    [Fact]
    public void ACastChoosesAgainAmongCallsOfOtherShapes() => Assert.Equal("(4 8 2 8 4)", Eval("""
        (list (.Length (System.BitConverter:GetBytes (cast System.Int32 1))) (.Length (System.BitConverter:GetBytes 1))
              (.Length (System.BitConverter:GetBytes (cast System.Int16 1))) (.Length (System.BitConverter:GetBytes 1))
              (.Length (System.BitConverter:GetBytes (cast System.Int32 1))))
        """));

    // LeadingZeroCount has a uint overload, which a small integer prefers, and a ulong one for one that is too big.
    [Fact]
    public void AnIntegerChoosesByHowBigItIs() => Assert.Equal("(31 30 31 30 29)", Eval("""
        (define (zeros x) (System.Numerics.BitOperations:LeadingZeroCount x))
        (list (zeros 1) (zeros 8589934592) (zeros 1) (zeros 8589934592) (zeros 17179869184))
        """));

    [Fact]
    public void AnInstanceMethodChoosesPerShape() => Assert.Equal("(\"ab\" \"c\" \"5\" \"ab\")", Eval("""
        (define (go x) (.ToString (.Append (new System.Text.StringBuilder) x)))
        (list (go "ab") (go #\c) (go 5) (go "ab"))
        """));

    [Fact]
    public void AnAmbiguousCallStaysAnErrorWhenItIsRepeated()
    {
        using var evaluator = new Evaluator();
        for (var i = 0; i < 3; i++)
            Assert.Throws<EvalException>(() => evaluator.Eval(Parser.Parse("(System.BitConverter:GetBytes \"x\")")));
    }

    [Fact]
    public void ADelegateIsMadeForEachFunctionWrittenInALoop() => Assert.Equal("(3 2 1 0)", Eval("""
        (define (count-over n) (.Count (.Where (list 1 2 3) (lambda (x) (> x n)))))
        (list (count-over 0) (count-over 1) (count-over 2) (count-over 3))
        """));
}
