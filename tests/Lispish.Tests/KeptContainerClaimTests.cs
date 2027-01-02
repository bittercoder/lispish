using Lispish;

namespace Lispish.Tests;

/// <summary>When a container is given its type, and what is said of a write that it refuses (ADR 0013).</summary>
public class KeptContainerClaimTests
{
    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static EvalException Refused(string source) => Assert.Throws<EvalException>(() => Run(source));

    private const string Numbers = "(defn numbers [(x :type (Atom Number))] x) ";

    [Theory]
    [InlineData("LazySeq")]
    [InlineData("Seq")]
    public void AnAtomMadeLaterInARecordsLazySequenceIsClaimed(string sequence) =>
        Assert.Contains("(Atom Number)", Refused(Numbers
            + $"(defrecord Box [(cells :type ({sequence} (Atom Integer)))]) (def a (atom 1)) "
            + "(def b (Box (map (fn [_] a) (list 1)))) (numbers a) (first (:cells b))").Message);

    [Theory]
    [InlineData("(defn f [(x :type (Atom Integer)) (y :type (Atom Integer))] x) (try (f a \"s\") (catch System.Exception e nil))")]
    [InlineData("(defn f [(x :type (Atom Integer)) (y :type String)] x) (try (f a 1) (catch System.Exception e nil))")]
    [InlineData("(defrecord Pair [(x :type (Atom Integer)) (y :type String)]) (try (Pair a 1) (catch System.Exception e nil))")]
    public void ARefusedCallClaimsNoArgument(string call) =>
        Assert.Equal("1", Run($"{Numbers}(def a (atom 1)) {call} @(numbers a)"));

    [Fact]
    public void ARefusedProtocolCallClaimsNoArgument() =>
        Assert.Equal("1", Run(Numbers + "(defprotocol P (p [this (x :type (Atom Integer)) (y :type String)])) "
            + "(defrecord R []) (def a (atom 1)) (try (p (R) a 1) (catch System.Exception e nil)) @(numbers a)"));

    [Fact]
    public void AnAtomMadeAfterTheFirstItemsOfARecordsSequenceIsClaimed() =>
        Assert.Contains("(Atom Number)", Refused(Numbers
            + "(defrecord Box [(cells :type (Seq (Atom Integer)))]) (def a (atom 1)) "
            + "(def b (Box (cons (atom 2) (map (fn [_] a) (list 1))))) (numbers a) (count (:cells b))").Message);

    [Theory]
    [InlineData("(def a (atom [1])) (defn f [(x :type (Atom (Vector Integer)))] x) (f a) (reset! a [1 \"x\"])")]
    [InlineData("(def a (atom [1])) (defn f [(x :type (Atom (Vector Integer)))] x) (f a) (swap! a conj \"x\")")]
    [InlineData("(def d (mutable-dict)) (defn f [(x :type (MutableDictionary String (Vector Integer)))] x) (f d) (put! d \"k\" [1 \"x\"])")]
    public void ARefusedWriteNamesTheItemThatIsWrong(string source) =>
        Assert.Contains("item 2", Refused(source).Message);
}
