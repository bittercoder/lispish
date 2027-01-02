using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What is narrowed after a function that never returns, by cond and case, and by a lazy sequence test.</summary>
public sealed class StrictNarrowingAfterTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn text [(s :type String)] :returns Integer 1)
        (defn fail [] :returns Nothing (raise-error "no"))

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(x :type (or String nil))] :returns Integer (when (nil? x) (fail)) (text x))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns Integer (if (some? x) nil (fail)) (text x))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns Integer (cond (nil? x) (throw (new System.Exception \"no\")) :else nil) (text x))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns Integer (cond (nil? x) (fail)) (text x))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns Integer (cond (some? x) 1 :else (fail)) (text x))")]
    [InlineData("(defn f [(x :type (or String Integer))] :returns Integer (case x \"a\" (text x) 0))")]
    [InlineData("(defn f [(x :type (or String Integer))] :returns Integer (case x (\"a\" \"b\") (text x) 0))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns Integer (case x nil 0 (text x)))")]
    public void A_name_is_narrowed(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [(x :type (or String nil))] :returns Integer (cond (nil? x) 0 :else nil) (text x))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns Integer (cond true 1 (nil? x) (fail)) (text x))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns Integer (cond (some? x) 1) (text x))")]
    [InlineData("(defn f [(x :type (or String Integer))] :returns Integer (case x 1 0 (text x)))")]
    public void A_name_is_not_narrowed_where_it_may_not_be(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("LazySeq")]
    [InlineData("Seq")]
    public void A_test_of_a_lazy_sequence_says_nothing_of_its_items(string kind) => Assert.Equal("strict", Assert.Single(
        Found($"(defn f [(s :type Any)] :returns Integer (if (matches? ({kind} String) s) (text (first s)) 0))")).Code);
}
