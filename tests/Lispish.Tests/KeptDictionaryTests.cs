using Lispish;

namespace Lispish.Tests;

/// <summary>A mutable dictionary keeps the types it is first declared with, and checks each write (ADR 0013).</summary>
public class KeptDictionaryTests
{
    private const string Typed =
        "(defn f [(d :type (MutableDictionary String Integer))] :returns Any d) (def d (mutable-dict (Object Object))) (f d) ";

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static string Refused(string source) => Assert.Throws<EvalException>(() => Run(source)).Message;

    [Theory]
    [InlineData("(put! d \"a\" \"x\")")]
    [InlineData("(put! d :a 1)")]
    [InlineData("(.Add d \"a\" \"x\")")]
    [InlineData("(.TryAdd d 1 1)")]
    [InlineData("(set! (.Item d \"a\") \"x\")")]
    [InlineData("(defn g [(x :type MutableDictionary)] (put! x \"a\" \"x\")) (g d)")]
    public void AWrongWriteIsRefused(string write)
    {
        var error = Assert.Throws<EvalException>(() => Run(Typed + write));
        Assert.Matches("type (String|Integer)", error.Message);
    }

    [Fact]
    public void AWriteOfTheTypeIsMade() =>
        Assert.Equal("3", Run(Typed + "(put! d \"a\" 1) (.Add d \"b\" 2) (+ (get d \"a\") (get d \"b\"))"));

    [Theory]
    [InlineData("(defn g [(x :type (MutableDictionary String Number))] x) (g d)")]
    [InlineData("(defn g [(x :type (MutableDictionary Keyword Integer))] x) (g d)")]
    [InlineData("(defn g [(x :type (MutableDictionary String Integer))] x) (g (new System.Collections.Generic.Dictionary<System.String,System.Object>))")]
    [InlineData("(defn g [(x :type (MutableDictionary String (Integer :min 1)))] x) (g (new System.Collections.Generic.Dictionary<System.String,System.Int64>))")]
    public void AnotherTypeIsRefused(string source) => Assert.Contains("x must be", Refused(Typed + source));

    [Theory]
    [InlineData("(defn g [(x :type MutableDictionary)] :returns Integer (.Count x)) (g d)", "0")]
    [InlineData("(defn g [(x :type (MutableDictionary Any Any))] :returns Integer (.Count x)) (g d)", "0")]
    [InlineData("(defn g [(x :type (MutableDictionary String Any))] :returns Integer (.Count x)) (g d)", "0")]
    [InlineData("(def e (mutable-dict)) (matches? (MutableDictionary String Integer) e) (put! e 1 2) (get e 1)", "2")]
    [InlineData("(defn g [(x :type (MutableDictionary String Integer))] :returns Integer (.Count x)) (g (new System.Collections.Generic.Dictionary<System.String,System.Int64>))", "0")]
    [InlineData("(defn g [(x :type (MutableDictionary String String))] :returns Integer (.Count x)) (g (new System.Collections.Generic.Dictionary<System.String,System.String>))", "0")]
    public void WhatAsksNothingIsTaken(string source, string expected) => Assert.Equal(expected, Run(Typed + source));

    [Fact]
    public void AKeywordHeldForAnEnumValueBecomesIt() => Assert.Equal("true", Run(
        "(defenum Color :red :blue) (def e (mutable-dict (Object Object) (\"a\" :red))) " +
        "(defn g [(x :type (MutableDictionary String Color))] x) (g e) (put! e \"b\" :blue) " +
        "(and (matches? Color (get e \"a\")) (equals (get e \"b\") Color:Blue))"));

    [Fact]
    public void WritingAKeywordKeyAgainReplacesTheEntry() => Assert.Equal("2", Run(
        "(defenum Color :red :blue) (def e (mutable-dict (Object Object) (:red 1))) " +
        "(defn g [(x :type (MutableDictionary Color Integer))] x) (g e) (put! e :red 2) (+ (.Count e) (get e :red) -1)"));

    // Not generic itself, and a Dictionary<string,long> all the same.
    private sealed class Totals : Dictionary<string, long>;

    [Fact]
    public void ADerivedDictionaryHasTheTypesOfItsBase() => Assert.True(DictionaryTypes.Matches(
        new Totals(), new NamedType("String"), new NamedType("Integer")));

    [Fact]
    public void ADeclarationInACollectionOfKeywordsStillWorks() => Assert.Equal("2", Run(
        "(defenum Color :red :blue) (def e (mutable-dict (\"a\" :red))) " +
        "(defn g [(x :type (MutableDictionary String Color))] x) (g e) (put! e \"b\" :blue) (.Count e)"));

    [Fact]
    public void ACopySentToAProcessKeepsTheType()
    {
        using var evaluator = new Evaluator();
        SExprBase held = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Typed + "d")) held = evaluator.Eval(expression);
        var copy = (IKeptDictionary)((DotNetObject)MessageCopy.Of(held)).Value!;
        Assert.NotSame(((DotNetObject)held).Value, copy);
        Assert.Equal("Integer", copy.Keeps!.Value!.Type.ToString());
        Assert.Throws<EvalException>(() => copy.Add("a", "x"));
    }
}
