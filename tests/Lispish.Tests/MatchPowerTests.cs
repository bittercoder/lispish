using Lispish;

namespace Lispish.Tests;

/// <summary>Record, sequence and dictionary patterns, the Racket-style combinators, defpattern, and exhaustiveness.</summary>
public class MatchPowerTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    private const string Point = "(defrecord point (x y))\n";

    [Theory]
    [InlineData("(match (point 1 2) (point x y) (+ x y))", "3")]
    [InlineData("(match (point 0 2) (point 0 y) y (point x _) x)", "2")]
    [InlineData("(match (point 5 2) (point 0 y) y (point x _) x)", "5")]
    [InlineData("(match 7 (point x y) :point :else :other)", ":other")]
    public void ARecordPatternNamesTheFieldsInOrder(string source, string expected) =>
        Assert.Equal(expected, Eval(Point + source));

    [Fact]
    public void ARecordPatternChecksItsFieldCount() =>
        Fails("point has 2 fields, but the pattern names 1", Point + "(match (point 1 2) (point x) x)");

    [Fact]
    public void ARecordPatternNestsInsideARecord() =>
        Assert.Equal("4", Eval(Point + "(defrecord seg (a b))(match (seg (point 1 2) (point 3 4)) (seg _ (point _ y)) y)"));

    [Theory]
    [InlineData("(match '(1 2 3) (list a b c) (+ a b c))", "6")]
    [InlineData("(match '(1 2 3) (list a & rest) rest)", "(2 3)")]
    [InlineData("(match '() (list) :empty (list _ & _) :some)", ":empty")]
    [InlineData("(match '(1) (list) :empty (list _ & _) :some)", ":some")]
    [InlineData("(match '(1 2 3) (list a b) :two :else :other)", ":other")]
    [InlineData("(match '(1 (2 3)) (list a (list b c)) (+ a b c))", "6")]
    [InlineData("(match 5 (list a) :list :else :other)", ":other")]
    [InlineData("(match \"ab\" (list a) :list :else :other)", ":other")]
    [InlineData("(match '(1 2) (list 1 x) x (list _ _) :no :else :none)", "2")]
    public void AListPatternTakesASequenceApart(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void AListPatternFitsAnyNetSequence() =>
        Assert.Equal("3", Eval("(match (as System.Int32[] (list 1 2)) (list a b) (+ a b))"));

    [Theory]
    [InlineData("(match (mutable-dict (\"a\" 1) (\"b\" 2)) (dict \"a\" x \"b\" y) (+ x y))", "3")]
    [InlineData("(match (mutable-dict (\"a\" 1)) (dict \"a\" x \"b\" y) :both :else :missing)", ":missing")]
    [InlineData("(match (mutable-dict (\"a\" 1)) (dict \"a\" 1) :one :else :other)", ":one")]
    [InlineData("(match 5 (dict \"a\" x) :d :else :other)", ":other")]
    [InlineData("(match (mutable-dict (:k (mutable-dict (\"n\" 4)))) (dict :k (dict \"n\" n)) n)", "4")]
    public void ADictPatternReadsKeys(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(match 5 (? even? n) :even (? odd? n) n)", "5")]
    [InlineData("(match 4 (? even?) :even :else :odd)", ":even")]
    [InlineData("(match 4 (? (lambda (x) (> x 3)) n) n)", "4")]
    [InlineData("(match \"a\" (and (string s) (? (lambda (x) (= (count x) 1)))) s :else :no)", "\"a\"")]
    [InlineData("(match 3 (and (long n) (? odd?)) n :else :no)", "3")]
    [InlineData("(match 3 (not 4) :not4 :else :four)", ":not4")]
    [InlineData("(match 4 (not 4) :not4 :else :four)", ":four")]
    [InlineData("(match 4 (not (or 1 2)) :other :else :low)", ":other")]
    [InlineData("(match 4 (app (lambda (x) (* x x)) n) n)", "16")]
    [InlineData("(match '(1 2) (app count 2) :two :else :other)", ":two")]
    [InlineData("(match 'a 'a :yes :else :no)", ":yes")]
    [InlineData("(match '(1 2) '(1 2) :yes :else :no)", ":yes")]
    [InlineData("(let (limit 10) (match 10 (== limit) :at :else :no))", ":at")]
    [InlineData("(match 5 (and n (? (lambda (x) (> x 3)))) n)", "5")]
    public void TheCombinators(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void NotCannotBindNames() =>
        Fails("not cannot bind names", "(match 1 (not n) 1 :else 2)");

    [Fact]
    public void AndCannotBindANameTwice() =>
        Fails("duplicate field name: n", "(match 1 (and n n) 1 :else 2)");

    [Theory]
    [InlineData("(match 5 (number n) n)", "5")]
    [InlineData("(match 2.5 (number n) n)", "2.5")]
    [InlineData("(match 5 (number n) :when (> n 3) :big :else :small)", ":big")]
    [InlineData("(match \"x\" (number n) n :else :nan)", ":nan")]
    [InlineData("(match 5 (integer n) n :else :no)", "5")]
    [InlineData("(match 5.5 (integer n) n :else :no)", ":no")]
    public void NumberPatternsDoNotNeedTheExactType(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void ADefpatternRewritesToOtherPatterns() =>
        Assert.Equal(":pos", Eval("""
            (defpattern positive (p) `(and (number ,p) (? (lambda (x#) (> x# 0)))))
            (match 3 (positive n) :pos :else :no)
            """));

    [Fact]
    public void ADefpatternCanUseSeveralParametersAndBeUsedInsideOthers() =>
        Assert.Equal("3", Eval("""
            (defpattern pair (a b) `(list ,a ,b))
            (match '(1 (2 3)) (pair x (pair _ y)) y)
            """));

    [Fact]
    public void ADefpatternCanBeRecursive() =>
        Assert.Equal("2", Eval("""
            (defpattern second-of (p) `(list _ ,p & _))
            (match '(1 2 3) (second-of x) x)
            """));

    [Fact]
    public void ADefpatternCanBeUsedWithAGuardAndAlternatives() =>
        Assert.Equal(":ok", Eval("""
            (defpattern small (p) `(and (number ,p) (? (lambda (x#) (< x# 10)))))
            (match 20 (or (small _) 20) :ok :else :no)
            """));

    [Fact]
    public void ABooleanMatchHasToCoverBothValues() =>
        Fails("match: not exhaustive, missing false", "(match (> 1 0) true :yes true :also)");

    [Fact]
    public void ABooleanMatchOfBothValuesNeedsNoElse() =>
        Assert.Equal(":no", Eval("(match (> 0 1) true :yes false :no)"));

    [Fact]
    public void AListMatchHasToCoverEmptyAndNonEmpty() =>
        Fails("match: not exhaustive, missing (list _ & _)", "(match '() (list) :empty (list)  :again)");

    [Fact]
    public void AListMatchThatCoversBothNeedsNoElse() =>
        Assert.Equal(":some", Eval("(match '(1) (list) :empty (list _ & _) :some)"));

    [Fact]
    public void ListShapesNeedAFallback() =>
        Fails("not exhaustive", "(match '(1) (list a) 1 (list a b) 2)");

    [Fact]
    public void ASingleListClauseIsDestructuringAndNeedsNoElse() =>
        Assert.Equal("3", Eval("(match '(1 2) (list a b) (+ a b))"));

    [Fact]
    public void ASingleListClauseThatDoesNotFitThrows() =>
        Assert.Equal("\"match: no clause matches (1)\"",
            Eval("(try (match '(1) (list a b) 1) (catch NoMatchingClause e (.Message e)))"));

    [Fact]
    public void ARecordFieldCanBeBooleanExhaustive() =>
        Assert.Equal(":off", Eval("""
            (defunion sw (on) (flip flag))
            (match (flip false) (on) :on (flip true) :t (flip false) :off)
            """));

    [Fact]
    public void ARecordFieldThatMissesABooleanIsNotExhaustive() =>
        Fails("not exhaustive, missing flip", """
            (defunion sw (on) (flip flag))
            (match (on) (on) :on (flip true) :t)
            """);

    [Fact]
    public void ListPatternsWorkInsideCases() =>
        Assert.Equal("2", Eval("""
            (defunion box (full items) (blank))
            (match (full '(1 2)) (full (list _ x)) x (full _) 0 (blank) -1)
            """));

    [Fact]
    public void ARecursiveFunctionOverAList() =>
        Assert.Equal("6", Eval("""
            (define (total xs) (match xs (list) 0 (list x & more) (+ x (total more))))
            (total '(1 2 3))
            """));

    [Theory] // the case's constructor still works, so it is still a record
    [InlineData("(defunion u (circle r)) (defunion u (rect w h))")]
    [InlineData("(defrecord circle (r)) (defunion u (circle r)) (defunion u (rect w h))")]
    [InlineData("(defunion u (circle r)) (macroexpand '(defunion u (rect w h)))")]
    public void ACaseOfAReplacedUnionIsStillARecordPattern(string definitions) =>
        Assert.Equal("1", Eval(definitions + " (match (circle 1) (circle n) n :else 0)"));

    [Fact]
    public void ATypePatternCanHoldAConstant() =>
        Assert.Equal(":five", Eval("(match 5 (long 5) :five :else :no)"));

    [Theory]
    [InlineData("(match 6 (long 5) :five :else :no)")]
    [InlineData("(match 5 (long \"a\") :a :else :no)")]
    public void AConstantInATypePatternHasToBeEqual(string source) => Assert.Equal(":no", Eval(source));
}
