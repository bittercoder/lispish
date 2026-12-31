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
    public void WhatNothingCanBeIsSaidWhereWritten(string source) => Assert.StartsWith("nothing can be (and ", Fails(source));

    [Fact]
    public void OneTypeIsNotEnough() => Assert.Contains("is not a type", Fails("(defn f [(x :type (and String))] x)"));
}
