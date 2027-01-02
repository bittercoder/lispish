using Lispish;
using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check says of an atom or a dictionary that keeps a type, or may (ADR 0013).</summary>
public class KeptContainerCheckTests
{
    private const string Takers = """
        (defn ints [(a :type (Atom Integer))] :returns Any a)
        (defn numbers [(a :type (Atom Number))] :returns Any a)
        (defn scores [(d :type (MutableDictionary String Integer))] :returns Any d)
        (defn any-scores [(d :type (MutableDictionary String Number))] :returns Any d)

        """;

    private static IEnumerable<string> Errors(string mode, string source) =>
        new Checker(() => new Evaluator()).CheckText($"(language :types :{mode})\n{Takers}{source}")
            .Where(f => f.Severity == 1).Select(f => f.Message);

    [Theory]
    [InlineData("(defn f [(a :type (Atom Integer))] :returns Any (numbers a))")]
    [InlineData("(defn made [] :returns (Atom Integer) (atom 1)) (numbers (made))")]
    [InlineData("(defn f [(d :type (MutableDictionary String Integer))] :returns Any (any-scores d))")]
    [InlineData("(defn made [] :returns (MutableDictionary String Integer) (mutable-dict)) (any-scores (made))")]
    public void AContainerOfAnotherTypeIsReportedInBothModes(string source)
    {
        Assert.NotEmpty(Errors("loose", source));
        Assert.NotEmpty(Errors("strict", source));
    }

    [Theory]
    [InlineData("(defn f [(a :type Atom)] :returns Any (ints a))", "this is a plain")]
    [InlineData("(defn f [(d :type MutableDictionary)] :returns Any (scores d))", "this is a plain")]
    [InlineData("(def hits (atom 0)) (ints hits) (numbers hits)", "is also passed as (Atom Integer)")]
    [InlineData("(defn f [] :returns Any (let [x (atom 0)] (ints x) (numbers x)))", "is also passed as (Atom Integer)")]
    [InlineData("(def d (mutable-dict)) (scores d) (any-scores d)", "is also passed as (MutableDictionary String Integer)")]
    public void WhatMayKeepAnotherTypeIsReportedInStrictModeOnly(string source, string said)
    {
        Assert.Empty(Errors("loose", source));
        Assert.Contains(Errors("strict", source), m => m.Contains(said));
    }

    [Theory]
    [InlineData("(numbers (atom 0))")]
    [InlineData("(def hits (atom 0)) (ints hits) (ints hits)")]
    [InlineData("(scores (mutable-dict))")]
    [InlineData("(any-scores (mutable-dict (String Int64)))")]
    [InlineData("(defn f [(a :type (Atom Integer))] :returns Any (ints a))")]
    [InlineData("(def (hits :type (Atom Number)) (atom 0)) (numbers hits)")]
    public void WhatRunsIsNotReported(string source) => Assert.Empty(Errors("strict", source));
}
