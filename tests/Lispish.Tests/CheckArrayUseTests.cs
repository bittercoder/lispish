using Lispish.LanguageServer;

namespace Lispish.Tests;

public class CheckArrayUseTests
{
    private const string Array = "(def xs (.Split \"a,b\" \",\"))\n";

    private static string[] Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(finding => finding.Severity == 1).Select(finding => finding.Message)];

    [Theory]
    [InlineData("(conj xs \"c\")")]
    [InlineData("(-> xs (conj \"c\"))")]
    [InlineData("(defn f [(a :type (Array String))] (conj a \"c\"))")]
    [InlineData("(= xs [\"a\" \"b\"])")]
    [InlineData("(not= (list \"a\") xs)")]
    [InlineData("(= xs \"a\")")]
    [InlineData("(= xs {:a 1})")]
    [InlineData("(= xs #{\"a\"})")]
    [InlineData("(= 1 xs)")]
    [InlineData("(= :a xs)")]
    [InlineData("(/= xs nil [\"a\"])")]
    public void A_use_of_an_array_that_fails_when_run_is_reported(string source) =>
        Assert.Single(Errors(Array + source));

    [Theory]
    [InlineData("(conj (vec xs) \"c\")")]
    [InlineData("(= (vec xs) [\"a\" \"b\"])")]
    [InlineData("(= xs nil)")]
    [InlineData("(= xs (.Split \"a\" \",\"))")]
    [InlineData("(defn conj [a b] :returns Integer 1)\n(conj xs \"c\")")]
    public void A_use_of_an_array_that_runs_is_not(string source) => Assert.Empty(Errors(Array + source));
}
