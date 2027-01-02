using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>The type of a name that a type pattern of match binds.</summary>
[LooseByDefault]
public sealed class TypePatternBindingCheckTests
{
    private const string Definitions = """
        (language :types :strict)
        (defn text [(s :type String)] :returns Integer 1)
        (deftype Name String)

        """;

    private static List<string> Found(string body) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Definitions + body)
            .Where(f => f.Severity <= 2).Select(f => f.Message)
    ];

    [Theory]
    [InlineData("(defn f [v] (match v (Name n) n _ \"x\"))")]
    [InlineData("(defn f [v] (match v (or (Integer n) (Double n)) n _ 0))")]
    [InlineData("(defn f [v] (match v (and (Integer n) (? even?)) n _ 0))")]
    public void The_result_is_known(string body) => Assert.Empty(Found(body));

    [Theory]
    [InlineData("(defn f [v] (match v (Name n) (+ n 1) _ 0))")]
    [InlineData("(defn f [v] (match v (or (Integer n) (Double n)) (text n) _ 0))")]
    [InlineData("(defn f [v] (match v (and (Integer n) (? even?)) (text n) _ 0))")]
    public void A_wrong_use_is_reported(string body) => Assert.Single(Found(body));

    [Theory]
    [InlineData("(defn f [v] (match v (or (? string? n) (Integer n)) (text n) _ 0))")]
    [InlineData("(defn f [v] (match v (or (cons n _) (Integer n)) (text n) _ 0))")]
    public void A_name_that_one_alternative_says_nothing_of_is_unknown(string body) =>
        Assert.DoesNotContain(Found(body), message => message.Contains("Integer", StringComparison.Ordinal));
}
