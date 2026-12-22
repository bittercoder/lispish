using Lispish;

namespace Lispish.Tests;

/// <summary>
/// <c>(defunion name (case field...)...)</c> defines a type that is exactly one of its cases, each a record, and
/// <c>match</c> takes a value of it apart, with every case accounted for.
/// </summary>
public class UnionTests
{
    private const string Shape = """
        (defunion shape
          (circle radius)
          (rect width height)
          (dot))
        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Shape + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static EvalException Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Contains(message, error.Detail);
        return error;
    }

    [Theory]
    [InlineData("(defunion other (a) (b x))", "other")] // returns the union's name
    [InlineData("(circle 2)", "#<circle :radius 2>")]
    [InlineData("(circle-radius (circle 2))", "2")]
    [InlineData("(rect-height (rect 2 3))", "3")]
    [InlineData("(dot)", "#<dot>")]
    [InlineData("(circle? (circle 2))", "true")]
    [InlineData("(circle? (rect 1 2))", "false")]
    public void EachCaseIsARecord(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(shape? (circle 2))", "true")]
    [InlineData("(shape? (rect 1 2))", "true")]
    [InlineData("(shape? (dot))", "true")]
    [InlineData("(shape? 2)", "false")]
    [InlineData("(shape? nil)", "false")]
    [InlineData("(defrecord point (x y)) (shape? (point 1 2))", "false")]
    public void TheUnionTestsForAnyOfItsCases(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(defunion point (point x y)) (point? (point 1 2))", "true")]
    [InlineData("(defunion point (point x y)) (point? 1)", "false")]
    [InlineData("(defunion point (point x y)) (match (point 1 2) (point x y) y)", "2")]
    public void AUnionOfOneCaseCanShareItsName(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void ACaseCannotHaveTheNameOfAUnionWithOtherCases() =>
        Fails("defunion: tree is the name of the union, so it can only name a case that is the only one",
            "(defunion tree (tree left right) (leaf))");

    // Each defines a test called name?, so the second would replace the first.
    [Fact]
    public void ACaseCannotHaveTheNameOfAnotherUnion() =>
        Fails("defunion: shape is already the name of a union",
            "(defunion drawing (shape) (blank))");

    [Theory]
    [InlineData("(defunion circle (big) (small))")]
    [InlineData("(defunion circle (round r))")]
    public void AUnionCannotHaveTheNameOfAnotherUnionsCase(string source) =>
        Fails("defunion: circle is already a case of shape", source);

    [Fact]
    public void DefiningAUnionAgainIsNotAClash() =>
        Assert.Equal("true", Eval("(defunion a (x) (y)) (defunion a (x) (z)) (a? (z))"));

    [Theory]
    [InlineData("(match (circle 2) (circle r) (* r r) (rect w h) (* w h) (dot) 0)", "4")]
    [InlineData("(match (rect 2 3) (circle r) (* r r) (rect w h) (* w h) (dot) 0)", "6")]
    [InlineData("(match (dot) (circle r) (* r r) (rect w h) (* w h) (dot) 0)", "0")]
    [InlineData("(match (rect 2 3) (circle r) 1 :else 9)", "9")] // :else stands for the rest
    [InlineData("(match (circle 5) (circle r) 1 :else 9)", "1")]
    [InlineData("(match (rect 2 3) (circle _) 1 (rect _ h) h (dot) 0)", "3")] // _ takes the place of a field
    [InlineData("(match (circle 2) (circle r) (do (define a r) (* a 10)) :else 0)", "20")]
    [InlineData("(define r 7) (match (circle 2) (circle r) r :else 0)", "2")] // the pattern's names hide others
    [InlineData("(define (area s) (match s (circle r) r (rect w h) w (dot) 0)) (area (rect 4 5))", "4")]
    [InlineData("(define n 0) (match (circle 1) (circle r) 1 :else (define n 2)) n", "0")] // only one clause runs
    [InlineData("(match (shape-or-not (circle 3)) (circle r) r (rect w h) w (dot) 0)", "3")]
    public void MatchPicksTheClauseOfTheCase(string source, string expected) =>
        Assert.Equal(expected, Eval("(define (shape-or-not x) x) " + source));

    [Fact]
    public void MatchEvaluatesItsValueOnce() =>
        Assert.Equal("(1 3)", Eval("""
            (define calls (mutable-dict))
            (put! calls "n" 0)
            (define (next) (put! calls "n" (+ (get calls "n") 1)) (circle (get calls "n")))
            (list (match (next) (circle r) r :else 0) (do (next) (match (next) (circle r) r :else 0)))
            """));

    [Fact]
    public void ACaseMissingFromMatchIsAnErrorBeforeAnythingRuns() =>
        Fails("match: not exhaustive, missing rect and dot",
            "(define ran (mutable-dict)) (match (circle 1) (circle r) (put! ran \"yes\" true))");

    [Fact]
    public void OneMissingCaseIsNamed() =>
        Fails("match: not exhaustive, missing dot",
            "(match (circle 1) (circle r) 1 (rect w h) 2)");

    [Fact]
    public void ElseCoversWhatIsMissing() =>
        Assert.Equal("1", Eval("(match (circle 1) (circle r) 1 :else 2)"));

    [Fact]
    public void ARecordThatIsNotInAUnionIsMatchedByItsFields() =>
        Assert.Equal("1", Eval("(defrecord point (x y)) (match (point 1 2) (point x y) x :else 0)"));

    [Fact]
    public void CasesOfTwoUnionsCannotBeMixed() =>
        Fails("match: circle is a case of shape, but sheep is a case of animal",
            "(defunion animal (sheep) (goat)) (match (circle 1) (circle r) 1 (sheep) 2 :else 0)");

    [Fact]
    public void ACaseNeedsAPatternWithItsFields() =>
        Fails("match: rect has 2 fields, but the pattern names 1",
            "(match (rect 1 2) (rect w) w :else 0)");

    [Fact]
    public void AFieldCannotBeNamedTwice() =>
        Fails("match: duplicate field name: w", "(match (rect 2 3) (rect w w) w :else 0)");

    [Fact]
    public void ANameThatIsAnAccessorIsJustAName() =>
        Assert.Equal("(2 3)", Eval("(match (rect 2 3) (rect rect-height rect-width) (list rect-height rect-width) :else 0)"));

    [Fact]
    public void UnderscoreCanTakeTheFieldsPlaceMoreThanOnce() =>
        Assert.Equal("1", Eval("(match (rect 2 3) (rect _ _) 1 :else 0)"));

    [Fact]
    public void ACaseCanBeNamedOnlyOnce() =>
        Fails("match: circle is matched twice",
            "(match (circle 1) (circle r) 1 (circle q) 2 :else 0)");

    [Fact]
    public void AValueOfNoCaseIsAnErrorWhereItIsMatched()
    {
        var error = Assert.Throws<EvalException>(() =>
            Eval("(match 42 (circle r) 1 (rect w h) 2 (dot) 3)"));
        Assert.Contains("match: no clause matches 42", error.Detail);
        Assert.Equal(":caught", Eval("(try (match 42 (circle r) 1 (rect w h) 2 (dot) 3) " +
            "(catch NoMatchingClause e :caught))"));
    }

    [Theory]
    [InlineData("(defunion u)", "defunion: u needs at least one case")]
    [InlineData("(defunion u (a) (a))", "defunion: duplicate case: a")]
    [InlineData("(defunion u (a x x))", "defunion: duplicate field: x")]
    [InlineData("(defunion u 1)", "defunion: expected (case field...), got 1")]
    [InlineData("(defunion u (a 1))", "defunion: field names must be symbols, got 1")]
    [InlineData("(defunion 1 (a))", "defunion: expected a symbol to name the union, got 1")]
    [InlineData("(defunion other (circle))", "defunion: circle is already a case of shape")] // names are not shared
    public void DefinesOnlyWhatMakesSense(string source, string message) => Fails(message, source);

    [Fact]
    public void RedefiningAUnionReplacesItsCases() =>
        Assert.Equal("1", Eval("(defunion shape (blob)) (match (blob) (blob) 1)"));
}
