using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What a type pattern of match says of the name that is matched.</summary>
[LooseByDefault]
public sealed class TypePatternNarrowingTests
{
    private const string Definitions = """
        (language :types :strict)
        (defn text [(s :type String)] :returns Integer 1)
        (defn number [(n :type Integer)] :returns Integer n)
        (deftype Name String)

        """;

    private static List<string> Found(string body) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp",
                Definitions + "(defn f [(x :type (or String Integer))] :returns Integer " + body + ")")
            .Where(f => f.Severity <= 2).Select(f => f.Whole?.Text ?? f.Message)
    ];

    [Theory]
    [InlineData("(match x (String s) (text x) _ (number x))")]
    [InlineData("(match x (System.String s) (text x) _ (number x))")]
    [InlineData("(match x (Name s) (text x) _ (number x))")]
    [InlineData("(match x (Integer i) (number x) _ (text x))")]
    [InlineData("(match x (or nil (String v)) 0 _ (number x))")]
    [InlineData("(match x (String s) :when (= s \"a\") (text x) (String _) (text x) _ (number x))")]
    public void The_name_is_narrowed(string body) => Assert.Empty(Found(body));

    [Theory]
    [InlineData("(match x (String s) (number x) _ 0)", "the pattern has found to be String")]
    [InlineData("(match x (String s) 0 _ (text x))", "which is an Integer")]
    public void A_wrong_use_is_reported(string body, string said) => Assert.EndsWith(said, Assert.Single(Found(body)));

    // Each can leave a String for the later clause.
    [Theory]
    [InlineData("(match x (String s) :when (= s \"a\") 0 _ (number x))")]
    [InlineData("(match x (String s :Length 1) 0 _ (number x))")]
    [InlineData("(match x (String \"a\") 0 _ (number x))")]
    public void A_clause_that_can_fail_for_its_type_leaves_it(string body) =>
        Assert.EndsWith("may be another type", Assert.Single(Found(body)));
}
