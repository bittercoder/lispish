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

    [Theory]
    [InlineData("(defn f [(x :type (or String Integer nil))] :returns String (if (matches? (or String Integer) x) (need x) \"\"))")]
    [InlineData("(defn pick<T> [(x :type T)] :returns (or T Integer) x)\n(defn f [] :returns String (need (pick \"a\")))")]
    public void A_union_from_a_type_test_or_a_generic_result_is_reported(string source) =>
        Assert.Equal("other-case", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [(name :type String) (ready :type Boolean)] :returns String (need (if ready name 1)))")]
    [InlineData("(defn f [(ready :type Boolean)] :returns String (need (cond ready \"a\" :else 1)))")]
    [InlineData("(defn f [(ready :type Boolean)] :returns String (need (let [y (if ready 1 \"a\")] y)))")]
    public void A_union_that_branches_make_is_reported(string source) =>
        Assert.Equal("other-case", Assert.Single(Found(source)).Code);

    [Fact]
    public void A_union_of_types_that_may_fit_is_not_asked_about() =>
        Assert.Empty(Found("(defn small [(x :type (or (List Int32) (Map Keyword Int32)))] :returns String \"\")\n"
                           + "(defn f [(ready :type Boolean)] :returns String (small (if ready (list 1) {:a 1})))"));

    [Fact]
    public void A_predicate_that_calls_itself_is_read_once() =>
        Assert.DoesNotContain(
            Found("(defn all-ok? [n] :returns Boolean (or (nil? n) (and (:ok n) (all-ok? (:next n)))))\n"
                  + "(defn f [(n :type Any)] :returns Integer (if (all-ok? n) 1 0))"),
            f => f.Code == "other-case");

    [Fact]
    public void A_type_test_of_a_dictionary_entry_does_not_outlast_a_put() =>
        Assert.DoesNotContain(
            Found("(defn f [(d :type (MutableDictionary String Any))] :returns Integer\n"
                  + "  (if (string? (get d \"k\")) (do (put! d \"k\" 1) (inc (get d \"k\"))) 0))"),
            f => f.Code == "wrong-type");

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
