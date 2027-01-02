using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>A bare call of an async function gives a task, also where it is the result of another.</summary>
public class AsyncTailResultTests
{
    private const string Head = "(defn-async f [(n :type Integer)] :returns Integer ";

    private static string[] Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(finding => finding.Severity == 1).Select(finding => finding.Message)];

    [Theory]
    [InlineData("(if (= n 0) 1 (f (- n 1))))")]
    [InlineData("(cond (= n 0) 1 :else (let [m (- n 1)] (f m))))")]
    [InlineData("(when (> n 0) (println n)) (match n 0 1 _ (do (f (- n 1)))))")]
    [InlineData("(try (if (= n 0) 1 (f (- n 1))) (catch System.Exception e 0)))")]
    [InlineData("(f (- n 1)))")]
    public void A_bare_self_tail_call_is_reported_as_a_task(string body) =>
        Assert.Contains("gives a task", Assert.Single(Errors(Head + body)));

    [Fact]
    public void A_bare_tail_call_of_another_async_function_is_reported() => Assert.Contains("gives a task",
        Assert.Single(Errors("(defn-async g [] :returns Integer 1)\n(defn-async h [] :returns String (if true \"a\" (g)))")));

    [Theory]
    [InlineData(Head + "(if (= n 0) 1 (await (f (- n 1)))))")]
    [InlineData("(defn-async f [(n :type Integer)] :returns (Task Integer) (if (= n 0) (f 1) (f (- n 1))))")]
    [InlineData("(defn-async f [(n :type Integer)] :returns Object (f n))")]
    [InlineData(Head + "(f (- n 1)) 1)")]
    public void A_call_that_is_awaited_kept_as_a_task_or_not_the_result_is_not_reported(string source) =>
        Assert.Empty(Errors(source));
}
