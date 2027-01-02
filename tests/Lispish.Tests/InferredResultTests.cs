using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode works out of results that nothing declares.</summary>
public sealed class InferredResultTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn need [(s :type String)] :returns String s)

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(n :type Integer)] (case n 0 0 1))")]
    [InlineData("(defn f [(n :type Integer)] (case n 0 \"a\"))")]
    [InlineData("(defn f [(n :type Integer)] :returns String (need (case n 0 \"a\" (1 2) \"b\" \"c\")))")]
    [InlineData("(defn f [(n :type Integer)] :returns String (need (case n 0 \"a\")))")]
    public void A_case_has_a_known_result(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [(n :type Integer)] :returns String (need (case n 0 0 1)))")]
    [InlineData("(defn f [(n :type Integer)] :returns String (need (case n 0 0 (raise-error \"no\"))))")]
    public void A_case_of_a_wrong_value_is_reported(string source) =>
        Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);

    private const string Items = "(defn f [(v :type (Vector (or String Integer)))] :returns String ";

    [Theory]
    [InlineData("(need (first v)))")]
    [InlineData("(need (second v)))")]
    [InlineData("(need (last v)))")]
    [InlineData("(let [x (first v)] (need x)))")]
    [InlineData("(need (first (reverse v))))")]
    public void An_item_of_a_declared_union_may_be_another_type(string body) =>
        Assert.Equal("other-case", Assert.Single(Found(Items + body)).Code);

    [Theory]
    [InlineData("(let [x (first v)] (if (string? x) (need x) \"\")))")]
    [InlineData("(need (first [\"a\" 1])))")]
    [InlineData("(need (first [\"a\"])))")]
    public void An_item_that_is_tested_or_undeclared_is_not_asked_about(string body) =>
        Assert.DoesNotContain(Found(Items + body), f => f.Code == "other-case");
}
