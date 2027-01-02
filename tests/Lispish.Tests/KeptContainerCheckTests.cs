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

    private const string Holders = """
        (defrecord Box [(cell :type (Atom Integer))])
        (defn nested [(v :type (Vector (Atom Integer)))] :returns Any v)

        """;

    [Theory]
    [InlineData("(defn f [(a :type Atom)] :returns Any (Box a))", "this is a plain Atom")]
    [InlineData("(def (h :type Atom) (atom 1)) (def (c :type (Atom Integer)) h)", "this is a plain Atom")]
    [InlineData("(defn f [(a :type Atom)] :returns nil (def (c :type (Atom Integer)) (atom 1)) (set! c a) nil)", "this is a plain Atom")]
    [InlineData("(defn f [(v :type (Vector Atom))] :returns Any (nested v))", "this is declared (Vector Atom)")]
    [InlineData("(defn f [(a :type Atom)] :returns Any (nested [a]))", "this is a plain Atom")]
    [InlineData("(def hits (atom 0)) (Box hits) (numbers hits)", "is also passed as (Atom Integer)")]
    [InlineData("(defn f [(d :type (MutableDictionary String Int32))] :returns Any (scores d))", "this is declared (MutableDictionary String Int32)")]
    public void WhatMayBeRefusedInsideAnotherTypeIsReportedInStrictModeOnly(string source, string said)
    {
        Assert.Empty(Errors("loose", Holders + source));
        Assert.Contains(Errors("strict", Holders + source), m => m.Contains(said));
    }

    [Theory]
    [InlineData("(defn f [(a :type (Atom Number))] :returns Any (Box a))")]
    [InlineData("(defn f [(v :type (Vector (Atom Number)))] :returns Any (nested v))")]
    [InlineData("(defn sized [(d :type (MutableDictionary String Int64))] :returns Any d) (defn f [(d :type (MutableDictionary String Int32))] :returns Any (sized d))")]
    public void WhatKeepsAnotherTypeInsideAnotherIsReportedInBothModes(string source)
    {
        Assert.NotEmpty(Errors("loose", Holders + source));
        Assert.NotEmpty(Errors("strict", Holders + source));
    }

    [Theory]
    [InlineData("(.SetValue a \"x\" 0)")]
    [InlineData("(set! (.Item a 0) \"x\")")]
    public void AWrongWriteIntoADeclaredArrayIsReportedInStrictModeOnly(string write)
    {
        var source = $"(defn f [(a :type (Array Integer))] :returns nil {write} nil)";
        Assert.Empty(Errors("loose", source));
        Assert.NotEmpty(Errors("strict", source));
    }

    [Theory]
    [InlineData("(defn f [(a :type (Array Integer))] :returns nil (.SetValue a 2 0) (set! (.Item a 0) 3) nil)")]
    [InlineData("(defn f [(a :type Array)] :returns nil (.SetValue a \"x\" 0) nil)")]
    public void AWriteThatFitsIsNotReported(string source) => Assert.Empty(Errors("strict", source));

    [Fact]
    public void TheLaterOfTwoPlacesIsReported()
    {
        var found = Assert.Single(new Checker(() => new Evaluator()).CheckText(
            "(language :types :strict)\n" + Takers + "(def hits (atom 0))\n(def (c :type (Atom Integer)) hits)\n(numbers hits)"),
            f => f.Severity == 1);
        Assert.Equal("this is also passed as (Atom Integer)", found.Message);
    }

    [Theory]
    [InlineData("(Box (atom 1))")]
    [InlineData("(defn f [(a :type (Atom Integer))] :returns Any (Box a))")]
    [InlineData("(def (c :type (Atom Integer)) (atom 1)) (nested [c])")]
    [InlineData("(nested [(atom 1)])")]
    public void WhatRunsInsideAnotherTypeIsNotReported(string source) => Assert.Empty(Errors("strict", Holders + source));

    private const string Nests = """
        (defn in-map [(m :type (Map String (Atom Integer)))] :returns Any m)
        (defn in-shape [(m :type {:cell (Atom Integer)})] :returns Any m)
        (defn in-tuple [(m :type (Tuple (Atom Integer) String))] :returns Any m)

        """;

    [Theory]
    [InlineData("(defn f [(a :type Atom)] :returns Any (in-map {\"k\" a}))")]
    [InlineData("(defn f [(a :type Atom)] :returns Any (in-shape {:cell a}))")]
    [InlineData("(defn f [(a :type Atom)] :returns Any (in-tuple [a \"s\"]))")]
    [InlineData("(defn f [(t :type (Tuple Atom String))] :returns Any (in-tuple t))")]
    [InlineData("(defn f [(a :type Atom)] :returns (Atom Integer) a)")]
    [InlineData("(defn f [(a :type Atom)] :returns (Vector (Atom Integer)) [a])")]
    [InlineData("(defn f [(t :type (Tuple Atom String))] :returns Any (maybe t)) (defn maybe [(m :type (or nil (Tuple (Atom Integer) String)))] :returns Any m)")]
    [InlineData("(defprotocol P (p [this (a :type Atom)] :returns (Atom Integer))) (defrecord R []) (extend R P (p [this a] a))")]
    [InlineData("(def hits (atom 0)) (numbers hits) (in-map {\"k\" hits})")]
    [InlineData("(def hits (atom 0)) (numbers hits) (defn f [] :returns (Atom Integer) hits)")]
    public void WhatMayBeRefusedInAMapAShapeATupleOrAResultIsReportedInStrictModeOnly(string source)
    {
        Assert.Empty(Errors("loose", Nests + source));
        Assert.NotEmpty(Errors("strict", Nests + source));
    }

    [Theory]
    [InlineData("(in-map {\"k\" (atom 1)})")]
    [InlineData("(defn f [(a :type (Atom Integer))] :returns Any (in-shape {:cell a}))")]
    [InlineData("(defn f [(a :type (Atom Integer))] :returns (Vector (Atom Integer)) [a])")]
    [InlineData("(defn f [] :returns (Atom Integer) (atom 1))")]
    public void WhatRunsInAMapAShapeOrAResultIsNotReported(string source) =>
        Assert.Empty(Errors("strict", Nests + source));
}
