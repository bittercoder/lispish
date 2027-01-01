using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check reports once, reports of the language's own globals, and what tests narrow.</summary>
public sealed class TypeReportTests
{
    private const string Wanted = """
        (language :types :strict)
        (defn text [(s :type String)] :returns String s)
        (defn whole [(n :type Integer)] :returns Integer n)

        """;

    private static List<string> Found(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Wanted + code)
            .Where(f => f.Severity <= 2).Select(f => f.Message)
    ];

    [Theory]
    [InlineData("(defn f [(x :type Strin)] :returns String (text x))")]
    [InlineData("(defn f [(x :type (List Strin))] :returns String (text (first x)))")]
    [InlineData("(defn f [(x :type (Lis String))] :returns String (text x))")]
    public void A_bad_type_is_reported_once(string code) => Assert.Single(Found(code));

    [Theory]
    [InlineData("(inc append)")]
    [InlineData("(inc inc)")]
    [InlineData("(inc *args*)")]
    public void A_wrong_use_of_a_library_global_is_reported(string code) => Assert.NotEmpty(Found(code));

    [Theory]
    [InlineData("(defn f [] :returns Integer (let [count 0] (set! count 1) (whole (+ count 1))))")]
    [InlineData("(defn f [(count :type Integer)] :returns Integer (set! count 2) (whole count))")]
    public void A_name_of_the_program_is_not_taken_for_the_language_s(string code) => Assert.Empty(Found(code));

    [Theory]
    [InlineData("set?", "Set")]
    [InlineData("vector?", "Vector")]
    public void A_test_for_a_collection_narrows_what_is_unknown(string test, string type) =>
        Assert.Empty(Found($"(defn g [(v :type {type})] :returns Any v) (defn f [(x :type Any)] :returns Any (if ({test} x) (g x) nil))"));
}
