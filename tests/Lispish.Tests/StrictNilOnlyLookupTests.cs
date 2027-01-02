using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode says of a lookup that fits only when it gives nil, and of a Single literal.</summary>
public sealed class StrictNilOnlyLookupTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", "(language :types :strict)\n" + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(xs :type (List Integer))] :returns Any (count (first xs)))")]
    [InlineData("(defn f [(xs :type (List Integer))] :returns Any (let [y (second xs)] (count y)))")]
    [InlineData("(defn f [] :returns Any (count (first (list 1 2))))")]
    public void A_lookup_that_only_its_nil_gets_past_is_reported(string source) =>
        Assert.Equal("other-case", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [(xs :type (List String))] :returns Any (count (first xs)))")]
    [InlineData("(defn f [(xs :type (List (List Integer)))] :returns Any (count (first xs)))")]
    [InlineData("(defn f [(xs :type List)] :returns Any (count (first xs)))")]
    public void A_lookup_that_may_fit_is_not_reported(string source) =>
        Assert.DoesNotContain(Found(source), f => f.Code == "other-case");

    [Fact]
    public void A_Single_literal_has_a_type() =>
        Assert.Empty(Found("(defn f [(n :type Single)] :returns Single n)\n(def x 2.0f)\n(f x)"));

    [Fact]
    public void A_Single_literal_of_the_wrong_type_is_reported() =>
        Assert.Equal("wrong-type", Assert.Single(Found("(defn f [(s :type String)] :returns String s)\n(def x 2.0f)\n(f x)")).Code);
}
