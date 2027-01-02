using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode says of a function that another calls, as apply, map and filter do.</summary>
public sealed class StrictAppliedTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn number [(n :type Integer)] :returns Integer n)
        (defn even [(n :type Integer)] :returns Boolean true)

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(x :type List)] :returns Any (map number x))")]
    [InlineData("(defn f [(x :type Vector)] :returns Any (filter even x))")]
    [InlineData("(defn f [(x :type Any)] :returns Any (mapcat number x))")]
    [InlineData("(defn f [(x :type List)] :returns Any (->> x (map number)))")]
    [InlineData("(defn f [(x :type List)] :returns Any (apply number x))")]
    [InlineData("(defn f [(x :type Any)] :returns Any (apply number (list x)))")]
    [InlineData("(defn f [(x :type List)] :returns Any (map (fn [(n :type Integer)] n) x))")]
    public void Unknown_items_are_reported(string source) => Assert.Equal("strict", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [(x :type List)] :returns Any (apply total 1 x))", "strict")]
    [InlineData("(defn f [(x :type (List String))] :returns Any (apply total 1 x))", "wrong-type")]
    public void Items_for_a_rest_parameter_are_judged(string source, string code) => Assert.Equal(code, Assert.Single(
        Found("(defn total [& (ns :type Integer)] :returns Integer 1)\n" + source)).Code);

    [Theory]
    [InlineData("(defn f [] :returns Any (apply number (list \"a\")))", "wrong-type")]
    [InlineData("(defn f [(x :type (List String))] :returns Any (apply number x))", "wrong-type")]
    [InlineData("(defn f [(x :type (List Number))] :returns Any (apply number x))", "other-case")]
    [InlineData("(defn f [(x :type (List Number))] :returns Any (map number x))", "other-case")]
    public void A_wrong_item_is_reported(string source, string code) =>
        Assert.Equal(code, Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [(x :type (List Integer))] :returns Any (map number x))")]
    [InlineData("(defn f [(x :type (List Integer))] :returns Any (apply number x))")]
    [InlineData("(defn f [] :returns Any (apply number (list 1)))")]
    [InlineData("(defn f [(g :type Function) (x :type List)] :returns Any (map g x))")]
    [InlineData("(defn f [(x :type List)] :returns Any (map str x))")]
    public void What_fits_or_asks_nothing_is_not_reported(string source) => Assert.Empty(Found(source));
}
