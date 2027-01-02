using Lispish.LanguageServer;

namespace Lispish.Tests;

[LooseByDefault]
public sealed class MisplacedReturnsTests
{
    private static List<Finding> Check(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", "(language :types :strict)\n" + code)
            .Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [a :returns Integer] a)\n(f 1)")]
    [InlineData("(def f (fn [a :returns Integer] a))\n(f 1)")]
    [InlineData("(defn-async f [a :returns Integer] a)\n(await (f 1))")]
    [InlineData("(defprotocol Shape (area [shape :returns Number]))")]
    public void It_is_the_only_thing_reported_in_strict_mode(string code) =>
        Assert.Equal("this is inside the [ ]", Assert.Single(Check(code)).Message);

    [Fact]
    public void A_wrong_result_is_reported_once_it_is_moved() =>
        Assert.NotEmpty(Check("(defn f [(a :type String)] :returns Integer a)"));

    [Theory]
    [InlineData("(defn f [a :returns Integer] a)", "(defn f [a] :returns Integer a)")]
    [InlineData("(defn f [a :returns (List Integer) b] a)", "(defn f [a b] :returns (List Integer) a)")]
    public void The_fix_moves_it_after_the_parameters(string code, string moved)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(code));
        var edits = Assert.Single(error.Diagnostic.Fixes).Edits;
        var fixedCode = edits.OrderByDescending(e => e.At.Column)
            .Aggregate(code, (text, e) => text.Remove(e.At.Column - 1, e.Length).Insert(e.At.Column - 1, e.Text));
        Assert.Equal(moved, fixedCode);
    }

    [Fact]
    public void A_parameter_may_have_returns_as_its_default()
    {
        using var evaluator = new Evaluator();
        Assert.Equal(":returns", evaluator.EvalAll("(defn f [&optional (x :returns)] x) (f)").ToSyntax());
    }
}
