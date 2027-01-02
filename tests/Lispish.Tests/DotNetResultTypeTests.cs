using Lispish.LanguageServer;

namespace Lispish.Tests;

public class DotNetResultTypeTests
{
    private const string Takes = "(defn f [(n :type Integer)] n)\n";

    private static string[] Strict(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(finding => finding.Severity == 1).Select(finding => finding.Message)];

    [Theory]
    [InlineData("(f (.Split \"a b\" \" \"))")]
    [InlineData("(f (.ToCharArray \"ab\"))")]
    [InlineData("(f (System.IO.File:ReadAllLines \"x\"))")]
    [InlineData("(f (System.IO.File:ReadLines \"x\"))")]
    [InlineData("(f (first (.Split \"a b\" \" \")))")]
    [InlineData("(doseq [line (System.IO.File:ReadLines \"x\")] (f line))")]
    public void A_wrong_use_of_an_array_or_sequence_from_NET_is_reported(string source) =>
        Assert.NotEmpty(Strict(Takes + source));

    [Theory]
    [InlineData("(def words (.Split \"a b\" \" \"))\n(count words)\n(nth words 0)\n(map (fn [w] (.ToUpper w)) words)")]
    [InlineData("(def lines (System.IO.File:ReadAllLines \"x\"))\n(join \",\" lines)\n(filter (fn [l] (= l \"\")) lines)")]
    public void The_items_of_an_array_from_NET_are_known(string source) => Assert.Empty(Strict(source));

    [Theory]
    [InlineData("(str (float 6))", "\"6f\"")]
    [InlineData("(str [(float ##NaN) (float ##Inf) (float ##-Inf)])", "\"[##NaN ##Inf ##-Inf]\"")]
    [InlineData("(str (float ##Inf))", "\"##Inf\"")]
    [InlineData("(let [x (float 1.5)] (= (str [x]) (str \"[\" x \"]\")))", "true")]
    [InlineData("(%json {(float 6) (float 1.5)})", "\"{\\\"6\\\":1.5}\"")]
    public void A_Float_on_its_own_is_text_as_it_is_in_a_collection(string source, string expected) =>
        Assert.Equal(expected, Interop.Eval(source));
}
