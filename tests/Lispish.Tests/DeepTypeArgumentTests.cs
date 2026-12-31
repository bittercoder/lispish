namespace Lispish.Tests;

/// <summary>Type arguments of a union are checked all the way down when a value arrives, each node once.</summary>
public sealed class DeepTypeArgumentTests
{
    private const string Tree = """
        (defunion Tree<A> (leaf) (node (left :type (Tree A)) (v :type A) (right :type (Tree A))))
        (defn ints [(t :type (Tree Int32))] 1)

        """;

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private static EvalException Refused(string source) => Assert.Throws<EvalException>(() => Run(source));

    [Theory]
    [InlineData("""(ints (node (leaf) "x" (leaf)))""", "field v of t")]
    [InlineData("""(ints (node (node (leaf) "x" (leaf)) 1 (leaf)))""", "field v of field left of t")]
    public void AValueOfTheWrongTypeArgumentIsRefused(string call, string where) =>
        Assert.Contains(where, Refused(Tree + call).Message);

    [Theory]
    [InlineData("(ints (node (node (leaf) 1 (leaf)) 2 (leaf)))")]
    [InlineData("(ints (leaf))")]
    [InlineData("""(defn any [(t :type Tree)] 1) (any (node (leaf) "x" (leaf)))""")]
    [InlineData("""(defn f [(t :type (Tree Object))] 1) (f (node (leaf) "x" (leaf)))""")]
    public void AValueThatFitsIsTaken(string call) => Assert.Equal("1", Run(Tree + call));

    [Theory]
    [InlineData("(defunion T<A> (T (next :type (or (T A) nil)) (v :type A))) (defn f [(t :type (T Int32))] 1) (f (T (T nil \"x\") 1))")]
    [InlineData("(defunion R<A> (R (v :type A) (kids :type (List (R A))))) (defn f [(t :type (R Int32))] 1) (f (R 1 (list (R \"x\" '()))))")]
    [InlineData("(defunion R<A> (R (v :type A) (kids :type (Vector (R A))))) (defn f [(t :type (R Int32))] 1) (f (R 1 [(R \"x\" [])]))")]
    [InlineData("(defunion R<A> (R (items :type (List A)))) (defn f [(t :type (R Int32))] 1) (f (R (list 1 \"x\")))")]
    [InlineData("(defunion B<A> (b (v :type A))) (defunion W<A> (w (in :type (B A)))) (defn f [(t :type (W Int32))] 1) (f (w (b \"x\")))")]
    [InlineData("(defunion A<X> (a (next :type (or (B X) nil)))) (defunion B<X> (b (v :type X) (back :type (or (A X) nil)))) (defn f [(t :type (A Int32))] 1) (f (a (b 1 (a (b \"x\" nil)))))")]
    [InlineData("(defunion B<A> (b (v :type A))) (defn f [(t :type (List (B Int32)))] 1) (f (list (b 1))) (f (list (b \"x\")))")]
    public void EveryWayOfHoldingANodeIsFollowed(string source) => Refused(source);

    [Theory]
    [InlineData("(defunion J<A> (obj (m :type (Map String (J A))) (v :type A))) (defn f [(t :type (J Int32))] 1) (f (obj {} 1))")]
    [InlineData("(defunion J<A> (obj (m :type (or (List (J A)) nil)) (v :type A))) (defn f [(t :type (J Int32))] 1) (f (obj nil 1))")]
    [InlineData("(defunion Box<A> (box (v :type A))) (defunion W<A> (w (in :type (or (Box A) (Box String))))) (defn f [(t :type (W Int32))] 1) (f (w (box \"s\")))")]
    public void WhatAnyChoiceOrCollectionAllowsIsTaken(string source) => Assert.Equal("1", Run(source));

    [Theory]
    [InlineData("(Map Keyword (T A))", "{:k t}")]
    [InlineData("(Set (T A))", "#{t}")]
    [InlineData("(Tuple (T A) (T A))", "[t (leaf)]")]
    [InlineData("(or (List (T A)) nil)", "(list t)")]
    public void ADeepValueInACollectionNeedsNoStack(string kids, string held) => Assert.Equal("1", Run($"""
        (defunion T<A> (leaf) (node (kids :type {kids}) (v :type A)))
        (defn f [(t :type (T Int32))] 1)
        (f (loop [t (leaf) i 0] (if (< i 20000) (recur (node {held} i) (inc i)) t)))
        """));

    [Fact]
    public void AValueOfAnotherUnionIsWrongAsAWhole() => Assert.DoesNotContain("field", Refused(Tree
        + "(defunion Box<A> (box (v :type A))) (ints (box \"x\"))").Message);

    [Fact]
    public void ExplainGivesEveryWrongFieldByName()
    {
        var said = Run(Tree + """(explain (Tree Int32) (node (node (leaf) "a" (leaf)) "b" (leaf)))""");
        Assert.Contains(":at [:left :v]", said);
        Assert.Contains(":at [:v]", said);
    }

    [Fact]
    public void AListFoundToHoldOneTypeIsNotTakenForAnother() => Refused("""
        (defunion B<A> (b (v :type A)))
        (defn ints [(t :type (List (B Int32)))] 1)
        (defn strings [(t :type (List (B String)))] 1)
        (def all (list (b 1)))
        (ints all)
        (strings all)
        """);

    [Fact]
    public void ANodeFoundToBeOfOneTypeIsNotTakenForAnother() => Refused(Tree + """
        (defn strings [(t :type (Tree String))] 1)
        (def t (node (leaf) 1 (leaf)))
        (ints t)
        (strings t)
        """);

    [Fact]
    public void ADeepTreeNeedsNoStack() => Assert.Equal("1", Run(Tree + """
        (ints (loop [t (leaf) i 0] (if (< i 200000) (recur (node t i (leaf)) (inc i)) t)))
        """));

    [Fact]
    public void ARecursiveFunctionChecksEachNodeOnce()
    {
        var before = TypeArguments.NodesChecked;

        var sum = Run("""
            (defunion Tree<A> (leaf) (node (left :type (Tree A)) (v :type A) (right :type (Tree A))))
            (defn build [n] (if (= n 0) (leaf)
              (let [half (quot (dec n) 2)] (node (build half) 1 (build (- n 1 half))))))
            (defn total [(t :type (Tree Int32))]
              (match t (leaf) 0 (node l v r) (+ v (total l) (total r))))
            (def t (build 10000))
            (total t)
            (total t)
            """);

        Assert.Equal("10000", sum);
        // 10000 nodes, and the 10001 leaves between them.
        Assert.Equal(20001, TypeArguments.NodesChecked - before);
    }

    [Fact]
    public void WhatATestAllowsIsAskedEachTime() => Refused(Tree + """
        (def limit (atom 10))
        (defn small [(t :type (Tree (where Int32 (fn [x] (< x @limit)) "small")))] 1)
        (def t (node (leaf) 5 (leaf)))
        (small t)
        (reset! limit 1)
        (small t)
        """);
}
