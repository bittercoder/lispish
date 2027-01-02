using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>Where strict mode asks whether a declared union may be another type.</summary>
public sealed class StrictOtherChoiceTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn need [(s :type String)] :returns String s)
        (defn wants [(s :type (Set String))] :returns String "")
        (defrecord Box [(v :type (or String Integer))])
        (defn src [] :returns (or String Integer) "a")

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(x :type (or String Integer nil))] :returns String (if (some? x) (need x) \"\"))")]
    [InlineData("(defn f [(x :type (or String Integer nil))] :returns String (if (nil? x) \"\" (need x)))")]
    [InlineData("(defn f [(b :type Box)] :returns String (need (:v b)))")]
    [InlineData("(defn f [(b :type Box)] :returns String (let [{:keys [v]} b] (need v)))")]
    [InlineData("(defn f [] :returns String (need (src)))")]
    [InlineData("(defn f [] :returns String (let [y (src)] (need y)))")]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String (wants #{x}))")]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String (need (if true x \"a\")))")]
    public void A_declared_union_that_may_not_fit_is_reported(string source) =>
        Assert.Equal("other-case", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [(x :type (or String Integer nil))] :returns String (if (string? x) (need x) \"\"))")]
    [InlineData("(defn f [(b :type Box)] :returns String (if (string? (:v b)) (need (:v b)) \"\"))")]
    [InlineData("(defn f [(b :type Box)] :returns String (if (matches? String (:v b)) (need (:v b)) \"\"))")]
    [InlineData("(defn f [(b :type Box)] :returns String (if (integer? (:v b)) \"\" (need (:v b))))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (need (if (some? x) x \"a\")))")]
    [InlineData("(defn f [] :returns String (need (if true \"b\" \"a\")))")]
    public void A_union_that_fits_is_not_reported(string source) => Assert.Empty(Found(source));

    // The key may be added to the map later, so the code that a test of it guards is not an error.
    [Theory]
    [InlineData("(if (number? (:k m)) (inc (:k m)) 0)")]
    [InlineData("(if (= (:k m) 3) (inc (:k m)) 0)")]
    [InlineData("(if (= (:k m) v) (inc (:k m)) 0)")]
    [InlineData("(if (matches? Integer (:k m)) (inc (:k m)) 0)")]
    [InlineData("(if (number? (get m \"k\")) (inc (get m \"k\")) 0)")]
    [InlineData("(if (some? (get m \"k\")) (inc (get m \"k\")) 0)")]
    public void A_key_that_a_written_map_lacks_is_narrowed_by_a_test(string body) =>
        Assert.DoesNotContain(Found($"(defn f [(v :type Integer)] :returns Integer (let [m {{:a 1}}] {body}))"),
            f => f.Code == "wrong-type");

    [Theory]
    [InlineData("(if (number? (:k m)) 0 (inc (:k m)))")]
    [InlineData("(if (= (:k m) v) 0 (inc (:k m)))")]
    [InlineData("(if (number? (get m \"k\")) 0 (inc (get m \"k\")))")]
    public void A_key_that_a_test_has_not_found_is_still_nil(string body) =>
        Assert.Equal("wrong-type",
            Assert.Single(Found($"(defn f [(v :type Integer)] :returns Integer (let [m {{:a 1}}] {body}))")).Code);
}
