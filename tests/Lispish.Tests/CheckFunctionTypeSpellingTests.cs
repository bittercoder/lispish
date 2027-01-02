using Lispish.LanguageServer;

namespace Lispish.Tests;

public class CheckFunctionTypeSpellingTests
{
    private static string[] Messages(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Select(f => f.Message)];

    [Theory]
    [InlineData("(defn g [(f :type (Fn [Integer] Integer))] :returns Integer (f 1))")]
    [InlineData("(defn g [(f :type (fn [Integer] Integer))] :returns (Fn [Integer] Integer) f)")]
    public void A_function_type_written_with_a_capital_says_how_it_is_written(string source) =>
        Assert.Contains(Messages(source), m => m.Contains("lowercase fn", StringComparison.Ordinal));

    [Theory]
    [InlineData("(def (f :type (Fn Integer)) nil)")]
    [InlineData("(def (f :type (Fn)) nil)")]
    public void A_capital_Fn_with_parts_missing_is_not_said_to_need_only_a_lowercase_letter(string source)
    {
        var error = Assert.Throws<EvalException>(() =>
        {
            using var evaluator = new Evaluator();
            evaluator.EvalAll(source);
        });
        Assert.Contains("as in (fn [Integer] Integer).", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void A_type_of_the_program_named_Fn_is_still_its_own() =>
        Assert.Empty(Messages("(defrecord Fn [(n :type Integer)])\n(defn g [(f :type Fn)] :returns Integer (:n f))"));
}
