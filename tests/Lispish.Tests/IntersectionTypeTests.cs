using Lispish.LanguageServer;

namespace Lispish.Tests;

public class IntersectionTypeTests
{
    private const string Types = """
        (defprotocol Show (show [x]))
        (defprotocol Size (size [x]))
        (extend int Show (show [x] "n"))
        (extend int Size (size [x] 1))
        (extend string Show (show [x] x))

        """;

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Run(source)).Message;

    [Theory]
    [InlineData("(defn f [(x :type (and Show Size))] (size x)) (f 5)", "1")]
    [InlineData("(defn f [(x :type (and System.IComparable System.IFormattable))] 1) (f 5)", "1")]
    [InlineData("(defn f [(x :type (and {:a Integer} {:b String}))] (:b x)) (f {:a 1 :b \"x\"})", "\"x\"")]
    [InlineData("(deftype N {:n Number}) (defn f [(x :type (and N {:n Integer}))] (:n x)) (f {:n 2})", "2")]
    [InlineData("(deftype Named {:name String}) (defrecord o [(item :type (and Named {:n Integer}))]) (:n (:item (o {:name \"a\" :n 3})))", "3")]
    [InlineData("(defn f [(x :type (and Seq {:a Integer}))] 1) (f {:a 1})", "1")]
    [InlineData("(defn f [(x :type (and {:a (Optional String)} {:a (Optional Integer)}))] 1) (f {})", "1")]
    [InlineData("(defn f [(x :type (and (List Integer) (List String)))] 1) (f (list))", "1")]
    [InlineData("(deftype Tagged<T> (and T {:id Integer})) (defn f [(x :type (Tagged {:n String}))] (:n x)) (f {:n \"a\" :id 1})", "\"a\"")]
    public void AValueOfAllOfThemFits(string source, string expected) => Assert.Equal(expected, Run(Types + source));

    [Theory]
    [InlineData("(defn f [(x :type (and Show Size))] x) (f \"a\")", "f: x must be (and Show Size)")]
    [InlineData("(defn f [(x :type (and {:a Integer} {:b String}))] x) (f {:a 1})", "f: x is missing the key :b")]
    [InlineData("(defn f [(x :type (and System.IComparable System.IDisposable))] x) (f 5)", "f: x must be")]
    public void WhatLacksOneDoesNot(string source, string message) => Assert.StartsWith(message, Fails(Types + source));

    [Theory]
    [InlineData("(defn f [(x :type (and String Integer))] x)")]
    [InlineData("(defn f [(x :type (and {:a String} {:a Integer}))] x)")]
    [InlineData("(defrecord a []) (defrecord b []) (defn f [(x :type (and a b))] x)")]
    [InlineData("(deftype T (and nil Integer))")]
    [InlineData("(defn f [(x :type (and (Integer :min 0) String))] x)")]
    [InlineData("(defn f [(x :type (and (or String Keyword) Integer))] x)")]
    [InlineData("(defrecord cat []) (defn f [(x :type (and cat String))] x)")]
    [InlineData("(defrecord cat []) (defn f [(x :type (and cat {:a Integer}))] x)")]
    public void WhatNothingCanBeIsSaidWhereWritten(string source) => Assert.StartsWith("nothing can be (and ", Fails(source));

    [Theory]
    [InlineData("(defn f [(x :type (and String Integer))] x)")]
    [InlineData("(defn f [] :returns (and String Integer) 1)")]
    [InlineData("(deftype T (and String Integer))")]
    [InlineData("(defrecord r [(a :type (and String Integer))])")]
    [InlineData("(defunion U (u (a :type (and String Integer))))")]
    [InlineData("(def (x :type (and String Integer)) 1)")]
    [InlineData("(defn f [(x :type (List (and String Integer)))] x)")]
    [InlineData("(def v (expect (and String Integer) 1))")]
    [InlineData("(defn f [x] (matches? (and String Integer) x))")]
    [InlineData("(defn f [x] (explain (and {:a String} {:a Integer}) x))")]
    public void CheckCountsItAsAnError(string source)
    {
        var found = Assert.Single(Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source),
            f => f.Message == "no value is both String and Integer");
        Assert.Equal(1, found.Severity);
    }

    [Fact]
    public void CheckSaysNothingOfOneThatIsExpectedToFail() => Assert.DoesNotContain(
        Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp",
            "(require lispish.testing :refer (deftest throws?))\n(deftest t (throws? (matches? (and String Integer) 1)))"),
        f => f.Severity == 1);

    [Fact]
    public void OneTypeIsNotEnough() => Assert.Contains("is not a type", Fails("(defn f [(x :type (and String))] x)"));
}
