using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode says of unknown items that reach a function through some, reduce, sort-by and the like.</summary>
public sealed class StrictLinkedItemsTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn number [(n :type Integer)] :returns Integer n)
        (defn even [(n :type Integer)] :returns Boolean true)
        (defn total [(a :type Integer) (b :type Integer)] :returns Integer a)

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(x :type Seq)] :returns Any (some number x))")]
    [InlineData("(defn f [(x :type List)] :returns Any (every? even x))")]
    [InlineData("(defn f [(x :type List)] :returns Any (any? even x))")]
    [InlineData("(defn f [(x :type List)] :returns Any (take-while even x))")]
    [InlineData("(defn f [(x :type List)] :returns Any (reduce total x))")]
    [InlineData("(defn f [(x :type List)] :returns Any (reduce total 0 x))")]
    [InlineData("(defn f [(x :type Any)] :returns Any (reduce total x (list 1)))")]
    [InlineData("(defn f [(x :type List)] :returns Any (sort-by number x))")]
    [InlineData("(defn f [(x :type List)] :returns Any (->> x (some number)))")]
    [InlineData("(defn each<A> [(h :type (fn [A] A)) (xs :type (List A))] :returns Any nil)\n(defn f [(x :type List)] :returns Any (each number x))")]
    [InlineData("(defn each [(h :type (fn [Integer] Integer)) (xs :type List)] :returns Any (h (first xs)))")]
    public void Unknown_items_are_reported(string source) => Assert.Equal("strict", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [] :returns Any (sort-by number [\"a\"]))")]
    [InlineData("(defn f [(x :type (List String))] :returns Any (sort-by number x))")]
    [InlineData("(defn f [(x :type (List String))] :returns Any (some number x))")]
    [InlineData("(defn f [] :returns Any (reduce total 0 [\"a\"]))")]
    public void A_wrong_item_is_reported(string source) => Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [(x :type (List Integer))] :returns Any (some number x))")]
    [InlineData("(defn f [(x :type (List Integer))] :returns Any (reduce total x))")]
    [InlineData("(defn f [(x :type (List Integer))] :returns Any (sort-by number x))")]
    [InlineData("(defn f [(x :type (List String))] :returns Any (sort-by count > x))")]
    [InlineData("(defn f [(x :type List)] :returns Any (sort-by str x))")]
    [InlineData("(defn f [(g :type Function) (x :type List)] :returns Any (some g x))")]
    [InlineData("(defn each [(h :type (fn [Any] Integer)) (xs :type List)] :returns Any (h (first xs)))")]
    public void What_is_known_to_fit_is_not_reported(string source) => Assert.Empty(Found(source));
}
