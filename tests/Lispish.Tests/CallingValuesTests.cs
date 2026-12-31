using Lispish;

namespace Lispish.Tests;

/// <summary>Keywords and immutable maps, sets and vectors called to look something up.</summary>
public class CallingValuesTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(:a {:a 1})", "1")]
    [InlineData("(:b {:a 1})", "nil")]
    [InlineData("(:b {:a 1} 2)", "2")]
    [InlineData("(:a {:a nil} 2)", "nil")]
    [InlineData("(:a nil)", "nil")]
    [InlineData("(:a nil 2)", "2")]
    [InlineData("(def d (mutable-dict (:a 1))) (:a d)", "1")]
    [InlineData("(defn f [m] (:a m)) (f {:a 1})", "1")]
    public void AKeywordLooksItselfUp(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("({:a 1} :a)", "1")]
    [InlineData("({:a 1} :b)", "nil")]
    [InlineData("({:a 1} :b 2)", "2")]
    [InlineData("(def m {\"x\" 1}) (m \"x\")", "1")]
    [InlineData("({nil 1} nil)", "1")]
    public void AMapLooksAKeyUp(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(#{1 2} 2)", "2")]
    [InlineData("(#{1 2} 3)", "nil")]
    [InlineData("((set 1 2) 1)", "1")]
    public void ASetGivesTheItemItHolds(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("([10 20] 1)", "20")]
    [InlineData("(def v [10 20]) (v 0)", "10")]
    public void AVectorGivesTheItemAtAnIndex(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(map :a (list {:a 1} {:a 2}))", "(1 2)")]
    [InlineData("(map {:a 1} (list :a :b))", "(1 nil)")]
    [InlineData("(filter (fn [x] (has? #{1 3} x)) (list 1 2 3))", "(1 3)")]
    [InlineData("(map [10 20] (list 1 0))", "(20 10)")]
    [InlineData("(map :a (list {} {}) (list 1 2))", "(1 2)")]
    [InlineData("(apply :a (list {:a 1}))", "1")]
    [InlineData("(apply {:a 1} :a ())", "1")]
    [InlineData("(map (comp inc :a) (list {:a 1}))", "(2)")]
    [InlineData("((partial {:a 1} :b) 5)", "5")]
    [InlineData("((complement (fn [x] (has? #{1} x))) 1)", "false")]
    [InlineData("(def a (atom :x)) (swap! a {:x :y})", ":y")]
    [InlineData("(await ((fn-async [] (:a {:a 1}))))", "1")]
    [InlineData("(defn g [] (await (System.Threading.Tasks.Task:FromResult 1))) (await ((fn-async [] ({1 2} (await (System.Threading.Tasks.Task:FromResult 1))))))", "2")]
    public void TheyAreFunctionsWhereOneIsTaken(string source, string expected)
    {
        Assert.Equal(expected, Eval(source));
    }

    [Theory]
    [InlineData("(import System.Linq) (.ToList (.Select (list {:a 1} {:a 2}) :a))", "1 2")]
    [InlineData("(import System.Linq) (.ToList (.Where (list 1 2 3) (fn [x] (= x 2))))", "2")]
    [InlineData("(import System.Linq) (.ToList (.Select (list 1 0) [10 20]))", "20 10")]
    [InlineData("(import System.Linq) (.ToList (.Select (list :a) {:a 7}))", "7")]
    public void TheyConvertToDelegates(string source, string items)
    {
        using var evaluator = new Evaluator();
        var made = Assert.IsType<DotNetObject>(evaluator.EvalAll(source));
        var values = ((System.Collections.IEnumerable)made.Value).Cast<object>();
        Assert.Equal(items, string.Join(' ', values));
    }

    [Theory]
    [InlineData("(def d (mutable-dict (:a 1))) (d :a)")]
    [InlineData("(def s (mutable-set 1)) (s 1)")]
    public void AMutableCollectionIsNotAFunction(string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal("Not a function", error.Diagnostic.Title);
    }
}
