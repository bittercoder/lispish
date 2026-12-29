using Lispish;

namespace Lispish.Tests;

/// <summary>lispish.stm has a queue and a semaphore that wait by retry, so they join the transaction around them.</summary>
public class StmModuleTests
{
    private const string Require = "(require lispish.stm :as stm) ";

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + source).ToSyntax();
    }

    [Theory]
    [InlineData("(def q (stm/queue)) (stm/put! q 1) (stm/put! q 2) (list (stm/take! q) (stm/take! q))", "(1 2)")]
    [InlineData("(def q (stm/queue)) (stm/put! q 1) (stm/put! q 2) (stm/take! q) (stm/put! q 3) (list (stm/size q) (stm/take! q) (stm/take! q))", "(2 2 3)")]
    [InlineData("(def q (stm/queue)) (stm/put! q nil) (stm/size q)", "1")]
    [InlineData("(list (stm/queue? (stm/queue 2)) (stm/queue? 1) (immutable? (stm/queue)))", "(true false true)")]
    [InlineData("(def a (stm/queue)) (def b (stm/queue)) (stm/put! b :b) (dosync (or-else (stm/take! a) (stm/take! b)))", ":b")]
    [InlineData("(def a (stm/queue 1)) (stm/put! a 1) (dosync (or-else (stm/put! a 2) :full))", ":full")]
    [InlineData("(def q (stm/queue)) (def t (dosync-async (stm/take! q))) (stm/put! q :late) (await t)", ":late")]
    [InlineData("(def q (stm/queue 1)) (stm/put! q 1) (def t (dosync-async (stm/put! q 2))) (stm/take! q) (await t) (stm/take! q)", "2")]
    [InlineData("(def q (stm/queue)) (def n (tref 0)) (stm/put! q 1) (try (dosync (stm/take! q) (swap! n inc) (throw (new System.Exception \"no\"))) (catch System.Exception e nil)) (list (stm/size q) @n)", "(1 0)")]
    [InlineData("(def s (stm/semaphore 2)) (stm/acquire! s) (stm/acquire! s) (def full (stm/available s)) (stm/release! s) (list full (stm/available s))", "(0 1)")]
    [InlineData("(def s (stm/semaphore 1)) (list (stm/semaphore? s) (stm/semaphore? (stm/queue)))", "(true false)")]
    [InlineData("(def s (stm/semaphore 1)) (def got (stm/with-permit s (stm/available s))) (list got (stm/available s))", "(0 1)")]
    [InlineData("(def s (stm/semaphore 1)) (try (stm/with-permit s (throw (new System.Exception \"no\"))) (catch System.Exception e nil)) (stm/available s)", "1")]
    // A name in the body is the caller's, whatever the macro calls its own.
    [InlineData("(def s (stm/semaphore 1)) (def held 5) (stm/with-permit s held)", "5")]
    public void TheyDoWhatTheySay(string source, string expected) => Assert.Equal(expected, Eval(source));

    // Ten workers, three permits: never more than three at once.
    [Fact]
    public void ASemaphoreLimitsHowManyRunAtOnce() =>
        Assert.Equal("(true 3)", Eval(
            """
            (def permits (stm/semaphore 3))
            (def now (atom 0))
            (def most (atom 0))
            (defn-async work []
              (stm/with-permit permits
                (let [running (swap! now inc)]
                  (swap! most (fn [seen] (if (> running seen) running seen)))
                  (await (System.Threading.Tasks.Task:Delay 5))
                  (swap! now dec))))
            (def all (list (work) (work) (work) (work) (work) (work) (work) (work) (work) (work)))
            (doseq [each all] (await each))
            (list (<= @most 3) (stm/available permits))
            """));

    [Fact]
    public async Task AHostThatNeverWaitsIsToldToUseDosyncAsync()
    {
        using var evaluator = new Evaluator();
        var error = await Assert.ThrowsAsync<EvalException>(
            () => evaluator.EvalAllAsync(Require + "\n(def q (stm/queue))\n(stm/take! q)"));
        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("Cannot block here", shown);
        Assert.Contains("3 │ (stm/take! q)", shown);
        Assert.Contains("dosync-async", shown);
    }
}
