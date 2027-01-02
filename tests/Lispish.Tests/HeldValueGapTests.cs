using Lispish;
using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What is held or claimed where a value arrives other than once, through one parameter, at one place.</summary>
public class HeldValueGapTests
{
    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static EvalException Refused(string source) => Assert.Throws<EvalException>(() => Run(source));

    private static string[] Strict(string source) =>
        [.. new Checker(() => new Evaluator()).CheckText($"(language :types :strict)\n{source}")
            .Where(f => f.Severity == 1).Select(f => f.Message)];

    private const string Text = "(defn text [(n :type (Atom String))] n) ";

    [Theory]
    [InlineData("(expect (Tuple (Atom Integer) (Atom Number)) [a a])", "expect: the value is given one atom")]
    [InlineData("(defn give [x] :returns (Tuple (Atom Integer) (Atom Number)) [x x]) (give a)",
        "give: the result is given one atom")]
    [InlineData("(def (v :type (Tuple (Atom Integer) (Atom Number))) [a a])", "def: v is given one atom")]
    public void OneAtomGivenTwoTypesAtOnceIsRefusedAndKeepsNeither(string code, string said)
    {
        Assert.Contains(said, Refused($"(def a (atom 1)) {code}").Message);
        Assert.Contains("(Atom Integer)", Refused(
            $"{Text}(def a (atom 1)) (try {code} (catch System.Exception e nil)) (expect (Atom Integer) a) (text a)").Message);
    }

    [Fact]
    public void ARefusedHeldCallClaimsNoArgument() =>
        Assert.Equal("\"s\"", Run(Text + "(def a (atom 1)) (defn k [(f :type (fn [(Atom Integer) Integer] Any)) x] (f x \"no\")) "
            + "(try (k (fn [p q] p) a) (catch System.Exception e nil)) (reset! a \"s\") @(text a)"));

    private const string Bigger = "(defn check [n xs] (expect (LazySeq (where Integer (fn [v] (> v n)) \"big\")) xs)) ";

    [Fact]
    public void ALazySequenceIsCheckedAgainForATestThatReadsAnotherValue() =>
        Assert.Contains("big", Refused(Bigger + "(vec (check 10 (check 0 (map identity [1 2 3]))))").Message);

    [Fact]
    public void ALazySequenceOfFunctionsIsCheckedAgainForATestThatReadsAnotherValue() =>
        Assert.Contains("big", Refused(
            "(defn check [n xs] (expect (LazySeq (where (fn [Integer] Integer) (fn [g] (> (g 0) n)) \"big\")) xs)) "
            + "(vec (check 10 (check 0 (map identity [inc]))))").Message);

    [Fact]
    public void ALongRecursiveSequenceWithATestIsNotWrappedAtEveryStep() =>
        Assert.Equal("20000", Run("(def low 0) (defn ok [v] (> v low)) "
            + "(defn nat [n] (expect (LazySeq (where Integer ok \"positive\")) "
            + "(lazy-seq (if (> n 20000) [] (cons n (nat (+ n 1))))))) (count (vec (nat 1)))"));

    private const string Either = "(defn f [(xs :type (or (LazySeq Integer) (LazySeq String)))] (vec xs)) ";

    [Theory]
    [InlineData("(f (map identity [1 :k]))")]
    [InlineData("(f (map identity [1 \"a\"]))")]
    [InlineData("(f (map identity [:k]))")]
    [InlineData("(vec (expect (or (LazySeq Integer) (LazySeq String)) (map identity [\"a\" 1])))")]
    [InlineData("(defrecord R [(xs :type (or (LazySeq Integer) (LazySeq String)))]) (vec (:xs (R (map identity [1 \"a\"]))))")]
    public void AChoiceOfLazySequencesHasItemsOfOneChoice(string call) =>
        Assert.Contains("item", Refused(Either + call).Message);

    [Fact]
    public void ARecordsLazySequenceHasItsItemsChecked() =>
        Assert.Contains("item 2", Refused(
            "(defrecord R [(xs :type (LazySeq Integer))]) (vec (:xs (R (map identity [1 \"a\"]))))").Message);

    [Theory]
    [InlineData("(f (map identity [1 2]))", "[1 2]")]
    [InlineData("(f (map identity [\"a\"]))", "[\"a\"]")]
    [InlineData("(defn g [(xs :type (or (LazySeq Integer) (LazySeq String)))] (f xs)) (g (map identity [1 2]))", "[1 2]")]
    public void AChoiceOfLazySequencesTakesEitherOne(string call, string given) =>
        Assert.Equal(given, Run(Either + call));

    [Fact]
    public void ALongRecursiveSequenceOfAChoiceIsNotWrappedAtEveryStep() =>
        Assert.Equal("20000", Run("(defn nat [n] :returns (or (LazySeq Integer) (LazySeq String)) "
            + "(lazy-seq (if (> n 20000) [] (cons n (nat (+ n 1)))))) (count (vec (nat 1)))"));

    [Fact]
    public void AContainerOfFunctionsPassedAgainIsNotCopiedAgain()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(def fs [inc inc]) (defn same [(xs :type (Vector (fn [Integer] Integer)))] xs)");
        Assert.Same(evaluator.EvalAll("(same fs)"), evaluator.EvalAll("(same fs)"));
    }

    [Fact]
    public void ACopyOfFunctionsSaysWhichParameterEachCallWasFor()
    {
        const string Two = "(def fs [(fn [x] \"s\")]) "
            + "(defn one [(a :type (Vector (fn [Integer] Integer)))] ((first a) 1)) "
            + "(defn two [(b :type (Vector (fn [Integer] Integer)))] ((first b) 1)) (try (one fs) (catch System.Exception e nil)) ";
        Assert.Contains("of b", Refused(Two + "(two fs)").Message);
    }

    [Theory]
    [InlineData("(def d (mutable-dict (String Int32))) (put! d \"a\" 5) (get d \"a\")")]
    [InlineData("(def d (mutable-dict (Keyword Int32))) (put! d :a 5) (:a d)")]
    [InlineData("(def d (mutable-dict)) (defn f [(d :type (MutableDictionary String Int32))] d) (f d) (put! d \"a\" 5) (get d \"a\")")]
    public void AValueReadFromADictionaryOfSizedValuesHasTheSize(string code) =>
        Assert.Equal("Int32", Run($"(type-of (do {code}))"));

    [Fact]
    public void ArithmeticOfSizedIntegersIsCheckedAsAWholeNumber()
    {
        var said = Strict("(defn text [(s :type String)] :returns Any s) "
            + "(defn f [(a :type Int32) (b :type Byte)] :returns Any (text (+ a b)))");
        Assert.Contains("an Integer", Assert.Single(said));
        Assert.Empty(Strict("(defn whole [(n :type Integer)] :returns Integer n) "
            + "(defn f [(a :type Int32) (b :type Integer)] :returns Integer (whole (* a b)))"));
    }
}
