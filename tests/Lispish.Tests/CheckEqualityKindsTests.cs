using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What <c>check</c> says of <c>=</c> between values that a run refuses to compare.</summary>
public sealed class CheckEqualityKindsTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (import (System.Collections.Generic List HashSet))
        (defrecord Dog [name])
        (defrecord Cat [name])

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(println (= 1 \"a\"))")]
    [InlineData("(println (/= 1 2 :a))")]
    [InlineData("(println (not= \"a\" \\a))")]
    [InlineData("(println (= [1] {}))")]
    [InlineData("(println (= [1] #{1}))")]
    [InlineData("(println (= (Dog \"a\") (Cat \"a\")))")]
    [InlineData("(println (= (new List<long> [1]) [1]))")]
    [InlineData("(println (= (new HashSet<long>) 1))")]
    [InlineData("(def ids (new List<long> [1]))\n(println (= ids [1]))")]
    [InlineData("(def found (System.IO.File:ReadLines \"a\"))\n(println (= found [1]))")]
    [InlineData("(println (= (System.IO.File:ReadLines \"a\") [\"a\"]))")]
    [InlineData("(defn f [(s :type String) (n :type Integer)] :returns Boolean (= s n))")]
    public void Values_of_different_kinds_are_reported(string source) =>
        Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(println (= 1 1.5))")]
    [InlineData("(println (= [1] (list 1)))")]
    [InlineData("(println (= nil 1))")]
    [InlineData("(println (= (Dog \"a\") (Dog \"a\")))")]
    [InlineData("(println (equals 1 \"a\"))")]
    [InlineData("(println (= (new List<long>) (new HashSet<long>)))")]
    [InlineData("(println (= (new List<long>) nil))")]
    [InlineData("(defn f [(s :type (or String nil)) (n :type Integer)] :returns Boolean (= s n))")]
    [InlineData("(defn f [(s :type (or String Integer)) (n :type Integer)] :returns Boolean (= s n))")]
    [InlineData("(defn f [(s :type Seq)] :returns Boolean (= s [1]))")]
    [InlineData("(defn f [(s :type Any)] :returns Boolean (= s 1))")]
    public void What_a_run_compares_is_not_reported(string source) => Assert.Empty(Found(source));

    [Fact]
    public void An_item_of_a_collection_outside_System_Collections_Generic_has_its_type() => Assert.Equal("wrong-type",
        Assert.Single(Found(
            "(defn f [(n :type Integer)] :returns Integer n)\n(println (f (first (Lispish.Tests.NamesHeld:Observed))))")).Code);
}

/// <summary>Gives a collection that is not one of <c>System.Collections.Generic</c>.</summary>
public static class NamesHeld
{
    /// <summary>No names.</summary>
    public static System.Collections.ObjectModel.ObservableCollection<string> Observed() => [];
}
