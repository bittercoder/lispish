using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>check reports a record made in a way that the run rejects.</summary>
public sealed class RecordConstructorCheckTests
{
    private const string Record = "(defrecord Cup [(size :type Integer)])\n";

    private static List<Finding> Found(string mode, string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", $"(language :types :{mode})\n{Record}{source}").Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("loose", "(Cup \"big\")", "wrong-type")]
    [InlineData("strict", "(Cup \"big\")", "wrong-type")]
    [InlineData("loose", "(->Cup \"big\")", "undefined-symbol")]
    [InlineData("strict", "(->Cup \"big\")", "undefined-symbol")]
    [InlineData("loose", "(map->Cup {:size \"big\"})", "undefined-symbol")]
    [InlineData("loose", "(new Cup \"big\")", "unknown-type")]
    [InlineData("strict", "(new Cup 1)", "unknown-type")]
    [InlineData("strict", "(defn f [(s :type String)] :returns String s)\n(f (new Cup 1))", "unknown-type")]
    public void What_the_run_rejects_is_reported(string mode, string source, string code)
    {
        Assert.Equal(code, Assert.Single(Found(mode, source)).Code);
        using var evaluator = new Evaluator();
        Assert.ThrowsAny<EvalException>(() => evaluator.EvalAll(Record + source));
    }

    [Theory]
    [InlineData("(Cup 1)")]
    [InlineData("(defn ->Cup [(n :type Integer)] :returns Integer n)\n(->Cup 1)")]
    public void What_runs_is_not(string source) => Assert.Empty(Found("strict", source));
}
