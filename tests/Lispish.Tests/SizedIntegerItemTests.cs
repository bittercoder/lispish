using System.Reflection;

namespace Lispish.Tests;

public class SizedIntegerItemTests
{
    private static string Run(string program) => new Evaluator().EvalAll(program).ToSyntax();

    [Theory]
    [InlineData("(defn f [(xs :type (List Int32))] (type-of (first xs))) (f (list 1 2))", "Int32")]
    [InlineData("(defn f [(xs :type (Vector Int32))] (type-of (first xs))) (f [1 2])", "Int32")]
    [InlineData("(defn f [(xs :type (Set Int16))] (type-of (first xs))) (f #{1})", "Int16")]
    [InlineData("(defn f [(m :type (Map Int32 Int16))] (map type-of [(first (keys m)) (get m 1)])) (apply list (f {1 2}))", "(Int32 Int16)")]
    [InlineData("(defn f [(t :type (Vector (Vector Int32)))] (type-of (first (first t)))) (f [[1]])", "Int32")]
    [InlineData("(def (m :type {:a Int32}) {:a 1}) (type-of (:a m))", "Int32")]
    [InlineData("(def (m :type (Tuple Int32 String)) [1 \"a\"]) (type-of (first m))", "Int32")]
    [InlineData("(defunion Box<A> (full (x :type A))) (def (b :type (Box Int32)) (full 1)) (match b (full x) (type-of x))", "Int32")]
    [InlineData("(def (xs :type (List (or Int32 Integer))) (list 1)) (type-of (first xs))", "Integer")]
    [InlineData("(defn f [(xs :type (LazySeq Int32))] (type-of (first xs))) (f (map inc [1]))", "Int32")]
    [InlineData("(def (a :type (Atom Int32)) (atom 5)) (type-of (deref a))", "Int32")]
    [InlineData("(deftype Count Int32) (match 5 (Count i) (type-of i))", "Int32")]
    [InlineData("(defn f [(xs :type (Seq Int32))] (type-of (first xs))) (f (rest [1 2]))", "Int32")]
    [InlineData("(defn f [(xs :type (Seq Int32))] (type-of (first xs))) (f (cons 1 [2]))", "Int32")]
    [InlineData("(def (t :type (Tuple Int32 String)) (list 1 \"a\")) (type-of (first t))", "Int32")]
    [InlineData("(defn f [(x :type short :filter :exact)] (type-of x)) (def (n :type short) 1) (f n)", "Int16")]
    [InlineData("(match 5 (Int32 i) (type-of i))", "Int32")]
    public void WhatATypeHoldsGetsItsSize(string program, string expected) => Assert.Equal(expected, Run(program));

    [Fact]
    public void ACopyEqualsTheValueGivenWhichIsUnchanged() => Assert.Equal("(true Integer Int32)", Run(
        "(defn f [(xs :type (Vector Int32))] xs) (def a [1 2]) (def b (f a)) (list (= a b) (type-of (first a)) (type-of (first b)))"));

    [Fact]
    public void AValueIsCopiedOnce()
    {
        var evaluator = new Evaluator();
        evaluator.EvalAll("(defn f [(xs :type (Vector Int32))] xs) (def a [1 2]) (def b (f a))");
        var copy = evaluator.EvalAll("b");
        Assert.Same(copy, evaluator.EvalAll("(f a)"));
        Assert.Same(copy, evaluator.EvalAll("(f b)"));
    }

    [Fact]
    public void WhatConjAddsGetsASizeAtTheNextPass() => Assert.Equal("(Integer Int32)", Run(
        "(defn f [(xs :type (Vector Int32))] xs) (def a (conj (f [1]) 2)) (list (type-of (nth a 1)) (type-of (nth (f a) 1)))"));

    [Fact]
    public void AnEmptyVectorIsNotKept()
    {
        var evaluator = new Evaluator();
        evaluator.EvalAll("(defn f [(xs :type (Vector Int32))] xs) (f [])");
        var kept = (System.Runtime.CompilerServices.ConditionalWeakTable<SExprBase[], TypeExpr>)typeof(Evaluator).Assembly
            .GetType("Lispish.Sizes", throwOnError: true)!
            .GetField("SizedArrays", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Assert.False(kept.TryGetValue(System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsArray(
            System.Collections.Immutable.ImmutableArray<SExprBase>.Empty)!, out _));
    }

    [Fact]
    public void WhatIsLeftOfASizedListIsNotCopiedAgain()
    {
        var evaluator = new Evaluator();
        evaluator.EvalAll("(defn f [(xs :type (List Int32))] xs) (def a (f (list 1 2 3)))");
        Assert.Same(evaluator.EvalAll("(rest a)"), evaluator.EvalAll("(f (rest a))"));
    }

    [Fact]
    public void AUnionThatWasNotAskedIsStillAsked() => Assert.Throws<EvalException>(() => Run(
        "(defunion shape (circle r)) (defn f [(x :type (or (Vector Int32) (Vector shape)))] x) "
        + "(defn g [(x :type (Vector shape))] x) (def v [1 2]) (f v) (g v)"));

    [Fact]
    public void AskingGivesNoSize() => Assert.Equal("(true Integer)", Run(
        "(def a [1]) (list (matches? (Vector Int32) a) (type-of (first a)))"));

    [Theory]
    [InlineData("(defn f [(x :type Integer :rejects Int16)] x) (def (n :type Int16) 1) (f n)", false)]
    [InlineData("(defn f [(x :type Integer :rejects Int16)] x) (f 1)", true)]
    [InlineData("(defn f [(x :type Int32 :filter :exact)] x) (def (n :type Int32) 1) (f n)", true)]
    [InlineData("(defn f [(x :type Int32 :filter :exact)] x) (f 1)", false)]
    public void AFilterTellsSizesApart(string program, bool taken)
    {
        if (taken) Assert.Equal("1", Run(program));
        else Assert.Throws<EvalException>(() => Run(program));
    }
}
