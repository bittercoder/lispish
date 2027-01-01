namespace Lispish.LanguageServer.Tests;

/// <summary>What strict mode follows, so that the programs of the docs need no declarations for it.</summary>
public sealed class StrictDocsGapTests
{
    private const string Flow = "(flow pair (xs (flow/source (list 1 2))) (show (flow/sink println) :in xs))";

    [Theory]
    [InlineData(Flow + " (println (flow/->ascii pair))")]
    [InlineData("(println (flow/->ascii " + Flow + "))")]
    [InlineData("(pipeline doubled (flow/source (list 1 2)) (flow/sink println)) (println (flow/->ascii doubled))")]
    [InlineData("(def total (atom 0)) (swap! total (fn [n] (+ n 1)))")]
    [InlineData("(def total (atom 0)) (swap! total (fn [n x] (+ n x)) 2)")]
    [InlineData("(def total (agent 0)) (send total (fn [n] (/ n 0)))")]
    [InlineData("((fn [a b] (+ a b)) 1 2)")]
    public void Nothing_is_unknown(string program) => Assert.Empty(Found(program));

    [Theory]
    [InlineData("(def total (atom 0)) (swap! total (fn [s] (count s)))")]
    [InlineData("((fn [a] (+ a 1)) \"one\")")]
    public void What_does_not_fit_is_still_reported(string program) => Assert.NotEmpty(Found(program));

    private static IEnumerable<string> Found(string program) =>
        new Checker(() => new Evaluator()).CheckText("(language :types :strict)\n" + program)
            .Where(f => f.Severity <= 2).Select(f => f.Message);
}
