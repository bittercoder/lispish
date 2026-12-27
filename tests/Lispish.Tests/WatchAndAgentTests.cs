using Lispish;

namespace Lispish.Tests;

/// <summary>Atoms take watches and validators, and agents change their state by actions, as in Clojure.</summary>
public class WatchAndAgentTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private const string Log = "(def seen (atom []))\n(defn note [k r old new] (swap! seen conj [k old new]))\n";

    [Theory]
    [InlineData("(def a (atom 0))\n(add-watch a :w note)\n(reset! a 1)\n(swap! a inc)\n@seen", "[[:w 0 1] [:w 1 2]]")]
    [InlineData("(def a (atom 0))\n(add-watch a :w note)\n(compare-and-set! a 0 5)\n(compare-and-set! a 0 9)\n@seen", "[[:w 0 5]]")]
    [InlineData("(def a (atom 0))\n(add-watch a :w note)\n(remove-watch a :w)\n(reset! a 1)\n@seen", "[]")]
    [InlineData("(def a (atom 0))\n(add-watch a :w note)\n(add-watch a :w (fn [k r o n] (swap! seen conj :second)))\n(reset! a 1)\n@seen", "[:second]")]
    [InlineData("(def a (atom 2 :validator even?))\n(swap! a + 2)", "4")]
    [InlineData("(def a (atom 2 :validator even?))\n(try (swap! a inc) (catch System.Exception e (list :refused @a)))", "(:refused 2)")]
    [InlineData("(def a (atom 2))\n(set-validator! a even?)\n(try (reset! a 3) (catch System.Exception e @a))", "2")]
    [InlineData("(def a (atom 3))\n(try (set-validator! a even?) (catch System.Exception e (get-validator a)))", "nil")]
    [InlineData("(def a (atom 2))\n(set-validator! a even?)\n(set-validator! a nil)\n(reset! a 5)", "5")]
    public void Atoms_take_watches_and_validators(string source, string expected) =>
        Assert.Equal(expected, Eval(Log + source));

    [Theory]
    [InlineData("(def a (agent 0))\n(send a inc)\n(send-off a + 10)\n(await a)\n@a", "11")]
    [InlineData("(def a (agent []))\n(doseq [i (range 100)] (send a conj i))\n(await a)\n(= @a (vec (range 100)))", "true")]
    [InlineData("(def a (agent 0))\n(def b (agent 0))\n(send a inc)\n(send b + 2)\n(await a b)\n(list @a @b)", "(1 2)")]
    [InlineData("(def a (agent 0))\n(send a (fn [n] (send a inc) (+ n 10)))\n(<!! (timeout 50))\n(await a)\n@a", "11")]
    [InlineData("(def a (agent 0))\n(add-watch a :w note)\n(send a inc)\n(await a)\n@seen", "[[:w 0 1]]")]
    [InlineData("(def a (agent 0))\n(send a (fn [n] (System.Threading.Thread:Sleep 20) (inc n)))\n(await-for 5000 a)", "true")]
    [InlineData("(def a (agent 0))\n(send a (fn [n] (System.Threading.Thread:Sleep 500) (inc n)))\n(await-for 1 a)", "false")]
    [InlineData("(def a (agent 0 :error-mode :continue))\n(send a (fn [n] (/ n 0)))\n(send a inc)\n(await a)\n(list @a (agent-error a))", "(1 nil)")]
    [InlineData("(def a (agent 0 :error-handler (fn [ag e] (swap! seen conj :handled))))\n(send a (fn [n] (/ n 0)))\n(send a inc)\n(await a)\n(list @a @seen)", "(1 [:handled])")]
    [InlineData("(def a (agent 0 :validator even?))\n(set-error-mode! a :continue)\n(send a inc)\n(await a)\n@a", "0")]
    [InlineData("(defn-async f [] (def a (agent 1)) (send a inc) (await a) @a)\n(await (f))", "2")]
    [InlineData("(def a (agent 1))\n(list (agent? a) (agent? 1) (error-mode a))", "(true false :fail)")]
    [InlineData("(def a (agent 0 :error-handler (fn [ag e] nil)))\n(def p (spawn (fn-async [] (send a (fn [n] (self))) (await a))))\n(await (wait-exit p))\n@a", "0")]
    public void Agents_run_actions_one_at_a_time(string source, string expected) => Assert.Equal(expected, Eval(Log + source));

    [Fact]
    public async Task A_failed_agent_refuses_actions_until_restarted()
    {
        using var evaluator = new Evaluator { UnseenFailed = _ => { } };
        evaluator.EvalAll("(def a (agent 0))\n(send a (fn [n] (/ n 0)))");
        await Until(() => evaluator.EvalAll("(nil? (agent-error a))").ToSyntax() == "false");

        Assert.Contains("failed", Assert.Throws<EvalException>(() => evaluator.EvalAll("(send a inc)")).Message);
        Assert.Contains("failed", Assert.Throws<EvalException>(() => evaluator.EvalAll("(await a)")).Message);
        Assert.Equal("6", evaluator.EvalAll("(restart-agent a 5)\n(send a inc)\n(await a)\n@a").ToSyntax());
    }

    [Fact]
    public async Task An_action_that_fails_with_nothing_to_tell_is_reported()
    {
        var said = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var evaluator = new Evaluator { UnseenFailed = said.Enqueue };

        evaluator.EvalAll("(def a (agent 0))\n(send a (fn [n] (/ n 0)))");

        await Until(() => !said.IsEmpty);
        Assert.Contains("agent", said.First());
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }
}
