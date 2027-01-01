namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class UnclosedTests
{
    private static IReadOnlyList<Finding> Check(string text) =>
        Server.ForCheck(() => new Evaluator()).CheckText("file:///main.lsp", text);

    [Theory]
    [InlineData("(defn f [(x :type Integer)] x)\n(f \"one\"")]
    [InlineData("(defn f [(x :type Integer)] x)\n(defn g []\n  (f \"one\")")]
    [InlineData("(inc 1 2 3) ; a comment\n(let [a 1")]
    public void What_is_written_of_an_unclosed_form_is_checked(string text)
    {
        var findings = Check(text);

        Assert.Contains(findings, f => f.Parse is not null);
        Assert.Contains(findings, f => f.Code is "wrong-type" or "wrong-arity");
        Assert.All(findings, f => Assert.True(f.Range.End <= text.Length));
    }

    [Theory]
    [InlineData("(defn main [] (helper))\n(defn broken [x]\n  (inc x\n\n(defn helper [] 1)\n(main)")]
    [InlineData("(defn main [] (helper))\n(defn broken []\n  (let [x {:a 1\n\n(defn helper [] 1)\n(main)")]
    [InlineData("(let [a 1]\n  (+ a")]
    [InlineData("(defn f [x]")]
    [InlineData("(defn f [x]\n  (inc")]
    public void Nothing_but_the_missing_bracket_is_said_of_code_that_is_only_unfinished(string text) =>
        Assert.NotNull(Assert.Single(Check(text)).Parse);

    [Fact]
    public void What_follows_an_unfinished_definition_is_reported_where_it_is_written()
    {
        const string text = "(defn broken [x]\n  (inc x\n\n(inc 1 2 3)\n(defn other [] (inc 1 2 3))\n";

        var found = Check(text).Where(f => f.Code == "wrong-arity").Select(f => text[f.Range.Start..f.Range.End]);

        Assert.Contains("(inc 1 2 3)", found);
    }
}
