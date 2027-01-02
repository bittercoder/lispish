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
}
