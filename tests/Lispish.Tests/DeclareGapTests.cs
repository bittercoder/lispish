using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check and rename know of the inside of <c>declare</c>.</summary>
[LooseByDefault]
public sealed class DeclareGapTests
{
    private const string Fine =
        "(defn f [&key (mode :fast \"d\" :type (one-of :fast :safe)) (sep \",\" \"d\")]\n  (declare (only sep :when mode :safe))\n  1)\n(f)";

    private static IReadOnlyList<Finding> Check(string source) =>
        Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source);

    [Fact]
    public void A_rule_is_not_a_call() => Assert.Empty(Check(Fine));

    [Theory]
    [InlineData("(only sep :when mode :fsat)")]
    [InlineData("(only sep :when mode [:safe :fsat])")]
    [InlineData("(limit sep [:safe] :when mode :fsat)")]
    [InlineData("(limit mode [:fsat] :when sep \"a\")")]
    public void A_value_that_the_parameter_cannot_have_is_refused(string rule)
    {
        var source = Fine.Replace("(only sep :when mode :safe)", rule);
        using var evaluator = new Evaluator();
        var ran = Assert.ThrowsAny<EvalException>(() => evaluator.EvalAll(source));
        Assert.Contains("must be one of :fast or :safe", ran.Message);
        Assert.Contains(Check(source), f => (f.Whole?.Hint ?? f.Message).Contains(":fast") || f.Message.Contains(":fsat"));
    }

    [Fact]
    public void A_keyword_set_is_compared_as_it_is_written() =>
        Assert.ThrowsAny<EvalException>(() => { using var e = new Evaluator(); e.EvalAll(Fine.Replace(":when mode :safe", ":when mode :Safe")); });

    [Fact]
    public void Rename_reaches_the_names_in_a_rule()
    {
        var resolver = SymbolResolver.TryCreate(Fine)!;
        var resolved = resolver.Resolve(Fine.IndexOf("(sep", StringComparison.Ordinal) + 1)!;
        Assert.Contains(resolved.Occurrences, o => o.Range.Start == Fine.IndexOf("only sep", StringComparison.Ordinal) + 5);
    }
}
