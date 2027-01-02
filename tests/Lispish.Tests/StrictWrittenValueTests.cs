using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode keeps of a written map or a declared union when it is read another way.</summary>
public sealed class StrictWrittenValueTests
{
    private const string Need = "(language :types :strict)\n(defn need [(s :type String)] :returns String s)\n";

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Need + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [] :returns String (need (:k {:a 1})))")]
    [InlineData("(defn f [] :returns String (need (get {:a 1} :k)))")]
    [InlineData("(defn f [] :returns String (need (get {\"a\" 1} \"k\")))")]
    [InlineData("(def m {:a \"x\"})\n(defn f [] :returns String (need (:k m)))")]
    [InlineData("(defn f [] :returns String (need (get {:a \"x\"} :k 1)))")]
    public void A_key_that_a_written_map_lacks_gives_nil_or_the_default(string source) =>
        Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(def n (:k {:a 1}))")]
    [InlineData("(def n (get {:a 1} :k))")]
    [InlineData("(defn f [] :returns String (need (get {:a 1} :k \"x\")))")]
    [InlineData("(defn f [] :returns String (need (?? (:k {:a 1}) \"x\")))")]
    public void A_key_that_a_written_map_lacks_is_known(string source) => Assert.Empty(Found(source));

    // The key may be added to the map later, so the code that a test of it guards is not an error.
    [Theory]
    [InlineData("(defn f [] :returns Integer (if (some? (:b o)) (inc (:b o)) 0))")]
    [InlineData("(defn f [] :returns Integer (if (has? o :b) (inc (:b o)) 0))")]
    [InlineData("(defn f [] :returns Integer (if-let [v (:b o)] (inc v) 0))")]
    [InlineData("(defn f [] (when-let [v (:b o)] (need v)))")]
    [InlineData("(defn f [] :returns Integer (if (or (has? o :b) (some? (:b o))) (inc (:b o)) 0))")]
    public void A_key_that_a_test_has_found_is_not_nil(string source) =>
        Assert.DoesNotContain(Found("(def o {:a 1})\n" + source), f => f.Code == "wrong-type");

    // The key that is asked for may be the one that is worked out.
    [Theory]
    [InlineData("(defn f [(k :type Keyword)] :returns String (need (:b {k \"x\" :a \"y\"})))")]
    [InlineData("(defn f [(k :type Keyword)] :returns String (need (get {k \"x\" :a \"y\"} :b)))")]
    public void A_map_with_a_worked_out_key_lacks_nothing(string source) =>
        Assert.DoesNotContain(Found(source), f => f.Code == "wrong-type");

    [Theory]
    [InlineData("(let [z x] (need z))")]
    [InlineData("(let [y x z y] (need z))")]
    [InlineData("(match x z (need z))")]
    [InlineData("(let [{z :k} {:k x}] (need z))")]
    public void A_copy_of_a_union_that_may_not_fit_is_reported(string body)
    {
        var found = Assert.Single(Found($"(defn f [(x :type (or String Integer))] :returns String {body})"));

        Assert.Equal("other-case", found.Code);
        Assert.Contains("z may be another type", found.Whole!.Text);
    }

    [Theory]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String (let [z x] (if (string? z) (need z) \"\")))")]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String (if (string? x) (let [z x] (need z)) \"\"))")]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String (match x z :when (string? z) (need z) _ \"\"))")]
    public void A_copy_that_a_test_has_narrowed_fits(string source) => Assert.Empty(Found(source));

    [Fact]
    public void A_copy_returned_where_one_member_is_declared_is_reported() =>
        Assert.Equal("other-case", Assert.Single(
            Found("(defn f [(x :type (or String Integer))] :returns String (let [z x] z))")).Code);
}
