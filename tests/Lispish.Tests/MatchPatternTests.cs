using Lispish;

namespace Lispish.Tests;

/// <summary>Guards (<c>:when</c>), alternatives (<c>or</c>), nested patterns and constants in <c>match</c>.</summary>
public class MatchPatternTests
{
    private const string Shapes = """
        (defunion shape (circle radius) (rect width height) (dot))
        (defunion wrapper (boxed inner) (nothing))
        """;

    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Shapes + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Theory]
    [InlineData("(match 5 (long n) :when (> n 0) \"pos\" (long n) :when (< n 0) \"neg\" :else \"zero\")", "\"pos\"")]
    [InlineData("(match -5 (long n) :when (> n 0) \"pos\" (long n) :when (< n 0) \"neg\" :else \"zero\")", "\"neg\"")]
    [InlineData("(match 0 (long n) :when (> n 0) \"pos\" (long n) :when (< n 0) \"neg\" :else \"zero\")", "\"zero\"")]
    [InlineData("(match (rect 3 3) (rect w h) :when (= w h) :square (rect _ _) :rect :else :other)", ":square")]
    [InlineData("(match (rect 3 4) (rect w h) :when (= w h) :square (rect _ _) :rect :else :other)", ":rect")]
    public void AGuardFallsThroughToTheNextClause(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void AGuardedClauseDoesNotCoverItsCase() =>
        Fails("match: not exhaustive, missing circle",
            "(match (dot) (circle r) :when (> r 0) 1 (rect w h) 2 (dot) 3)");

    [Fact]
    public void AGuardedCaseIsCoveredByALaterClause() =>
        Assert.Equal("2", Eval("(match (circle 0) (circle r) :when (> r 0) 1 (circle _) 2 (rect w h) 3 (dot) 4)"));

    [Fact]
    public void ANoMatchAfterGuardsThrows() =>
        Fails("match: no clause matches 0", "(match 0 (long n) :when (> n 0) 1)");

    [Theory]
    [InlineData("(match 5 (or (long n) (double n)) n)", "5")]
    [InlineData("(match 2.5 (or (long n) (double n)) n)", "2.5")]
    [InlineData("(match \"x\" (or (long n) (double n)) n :else :no)", ":no")]
    [InlineData("(match (dot) (or (circle _) (rect _ _)) :shape (dot) :dot)", ":dot")]
    [InlineData("(match (circle 1) (or (circle _) (rect _ _)) :shape (dot) :dot)", ":shape")]
    [InlineData("(match (rect 1 2) (or (circle _) (rect _ _)) :shape (dot) :dot)", ":shape")]
    public void AlternativesShareOneResult(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void AlternativesMustBindTheSameNames() =>
        Fails("match: the alternatives of (or (circle r) (rect w h)) have to bind the same names",
            "(match (dot) (or (circle r) (rect w h)) 1 :else 0)");

    [Fact]
    public void AlternativesCoverTheirCases() =>
        Assert.Equal("1", Eval("(match (dot) (or (circle _) (rect _ _) (dot)) 1)"));

    [Theory]
    [InlineData("(match (boxed (circle 3)) (boxed (circle r)) r (boxed _) -1 (nothing) 0)", "3")]
    [InlineData("(match (boxed (dot)) (boxed (circle r)) r (boxed _) -1 (nothing) 0)", "-1")]
    [InlineData("(match (nothing) (boxed (circle r)) r (boxed _) -1 (nothing) 0)", "0")]
    [InlineData("(match (boxed (rect 2 5)) (boxed (rect w h)) (* w h) (boxed _) -1 (nothing) 0)", "10")]
    [InlineData("(match (boxed 5) (boxed (long n)) n (boxed _) -1 (nothing) 0)", "5")]
    [InlineData("(match (boxed \"a\") (boxed (long n)) n (boxed _) -1 (nothing) 0)", "-1")]
    [InlineData("(match (boxed (boxed (circle 7))) (boxed (boxed (circle r))) r :else 0)", "7")]
    [InlineData("(match (boxed (circle 3)) (boxed (circle r) ) :when (> r 5) :big (boxed _) :other (nothing) :none)", ":other")]
    public void PatternsNest(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void ANestedPatternDoesNotCoverItsCase() =>
        Fails("match: not exhaustive, missing boxed",
            "(match (nothing) (boxed (circle r)) r (nothing) 0)");

    [Theory]
    [InlineData("(match 0 0 :zero :else :other)", ":zero")]
    [InlineData("(match 1 0 :zero :else :other)", ":other")]
    [InlineData("(match \"a\" \"a\" 1 \"b\" 2 :else 3)", "1")]
    [InlineData("(match :go :stop 1 :go 2 :else 3)", "2")]
    [InlineData("(match (rect 0 4) (rect 0 h) h (rect w _) w :else 0)", "4")]
    [InlineData("(match (rect 3 4) (rect 0 h) h (rect w _) w :else 0)", "3")]
    [InlineData("(match (rect 3 4) (rect 3 4) :exact :else :no)", ":exact")]
    public void ConstantsMatchByEquality(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void ABareNameMatchesAnythingAndBindsIt() =>
        Assert.Equal("(1 :hit)", Eval("(list (match 1 x x) (match 2 (or 1 2) :hit))"));

    [Fact]
    public void ANameCannotBeBoundTwiceInOnePattern() =>
        Fails("match: duplicate field name: a",
            "(match (rect 2 3) (rect a a) a :else 0)");

    [Fact]
    public void AGuardSeesTheNamesOfItsPattern() =>
        Assert.Equal(":ok", Eval("(match (boxed (rect 3 4)) (boxed (rect w h)) :when (= (+ w 1) h) :ok :else :no)"));

    [Fact]
    public void GuardsAreNotRunWhenThePatternFails() =>
        Assert.Equal("0", Eval("(define hits 0) (match (dot) (circle r) :when (do (define hits 1) true) 1 :else 2) hits"));
}
