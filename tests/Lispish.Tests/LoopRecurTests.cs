using Lispish;

namespace Lispish.Tests;

/// <summary>loop and recur work as in Clojure, and take no stack.</summary>
public class LoopRecurTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(loop [i 0 acc 0] (if (< i 100000) (recur (inc i) (+ acc i)) acc))", "4999950000")]
    [InlineData("(loop [x 1 y (+ x 1)] y)", "2")]
    [InlineData("(loop [] 1)", "1")]
    [InlineData("(loop [i 0])", "nil")]
    [InlineData("(loop [[x & more] [1 2 3] sum 0] (if (some? x) (recur more (+ sum x)) sum))", "6")]
    [InlineData("(loop [i 0] (cond (< i 3) (recur (inc i)) :else i))", "3")]
    [InlineData("(loop [i 0] (when (< i 100000) (recur (inc i))))", "nil")]
    [InlineData("(loop [i 0 n 0] (if (< i 3) (recur (inc i) (+ n (loop [j 0] (if (< j i) (recur (inc j)) j)))) n))", "3")]
    [InlineData("(defn f [n] (if (pos? n) (recur (dec n)) :done))\n(f 100000)", ":done")]
    [InlineData("((fn [n acc] (if (pos? n) (recur (dec n) (conj acc n)) acc)) 3 [])", "[3 2 1]")]
    [InlineData("(defn f [n & more] (if (pos? n) (recur (dec n) (conj more n)) more))\n(f 2 9)", "(1 2 9)")]
    [InlineData("(defn f [[x & xs] n] (if (some? x) (recur xs (inc n)) n))\n(f [1 2 3] 0)", "3")]
    [InlineData("(defn-async f [n] (if (pos? n) (recur (dec n)) :done))\n(await (f 100000))", ":done")]
    [InlineData("(defn-async f [n acc] (if (pos? n) (let [x (await (go n))] (recur (dec n) (+ acc x))) acc))\n(await (f 20000 0))", "200010000")]
    [InlineData("(defn-async f [] (loop [i 0 sum 0] (if (< i 20000) (recur (inc i) (+ sum (await (go i)))) sum)))\n(await (f))", "199990000")]
    [InlineData("(await ((fn-async [n] (when (pos? n) (await (go 1)) (recur (dec n)))) 3))", "nil")]
    public void Recur_goes_round_again(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(recur 1)", "recur")]
    [InlineData("(loop [i] i)", "loop")]
    [InlineData("(loop (i 0) i)", "loop")]
    [InlineData("(loop [i 0] (recur 1 2))", "argument")]
    public void Mistakes_are_reported(string source, string expected) =>
        Assert.Contains(expected, Assert.Throws<EvalException>(() => Eval(source)).Message);

    [Fact]
    public void Recur_in_a_receive_clause_goes_round_the_loop_around_it()
    {
        using var evaluator = new Evaluator();
        var result = evaluator.EvalAll(
            """
            (def answer (atom nil))
            (def p (spawn (fn-async []
              (reset! answer
                (loop [total 0]
                  (receive :stop total
                           n (recur (+ total n))))))))
            (doseq [i (range 20000)] (send p 1))
            (send p :stop)
            (await (wait-exit p))
            @answer
            """);

        Assert.Equal("20000", result.ToSyntax());
    }

    private const string Again = "(defmacro again [& values] `(recur ~@values))\n";

    private const string Twice = Again + "(defmacro once-more [n] `(again ~n))\n";

    [Theory]
    [InlineData(Again + "(defn-async f [n] (if (< n 100000) (again (inc n)) n))\n(await (f 0))", "100000")]
    [InlineData(Again + "(defn-async f [n] (if (< n 20000) (do (await (go 1)) (again (inc n))) n))\n(await (f 0))", "20000")]
    [InlineData(Twice + "(defn-async f [n] (if (< n 20000) (do (await (go 1)) (once-more (inc n))) n))\n(await (f 0))", "20000")]
    [InlineData(Twice + "(defn-async f [n] (if (< n 100000) (once-more (inc n)) n))\n(await (f 0))", "100000")]
    [InlineData(Again + "(await ((fn-async [n] (if (< n 3) (do (await (go 1)) (again (inc n))) n)) 0))", "3")]
    [InlineData(Again + "(defn-async f [] (loop [i 0] (if (< i 3) (do (await (go 1)) (again (inc i))) i)))\n(await (f))", "3")]
    [InlineData(Again + "(defn-async f [n] (when (< n 3) (await (go 1)) (await (again (inc n)))))\n(await (f 0))", "nil")]
    public void Recur_from_a_macro_goes_round_an_async_function(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    private const string Scoped = "(defmacro scoped [& body] `((fn [] ~@body)))\n";

    // recur in the fn that the macro makes calls that fn again, not the async function around it.
    [Theory]
    [InlineData("(defn-async f [] (await (go 1)) (let [i (atom 0)] (scoped (if (< (swap! i inc) 3) (recur) @i))))\n(await (f))", "3")]
    [InlineData("(defn-async f [n] (scoped (if (< n 3) n (recur))))\n(await (f 0))", "0")]
    [InlineData("(defn-async f [] (let [i (atom 0)] (scoped (match (swap! i inc) 3 @i _ (recur)))))\n(await (f))", "3")]
    public void Recur_in_a_function_that_a_macro_makes_goes_round_it(string source, string expected) =>
        Assert.Equal(expected, Eval(Scoped + source));

    [Theory]
    [InlineData("(defn-async f [n] (if (< n 3) (+ 10 (recur (inc n))) n))\n(await (f 0))", "33")]
    [InlineData(Again + "(defn-async f [n] (if (< n 3) (+ 10 (again (inc n))) n))\n(await (f 0))", "33")]
    [InlineData(Again + "(defn-async f [n] (if (< n 3) (let [x (again (inc n))] (await (go 1)) (+ 10 x)) n))\n(await (f 0))", "33")]
    public void Recur_that_is_not_in_tail_position_gives_what_the_call_gives(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(loop [i 0] (if (< i 3) (match i 1 (recur (+ i 1)) n (recur (inc n))) i))")]
    [InlineData("(loop [i 0] (if (< i 3) (do (await (go 1)) (match i n (recur (inc n)))) i))")]
    public void A_match_in_a_loop_in_an_async_function_goes_round_the_loop(string loop) =>
        Assert.Equal("3", Eval($"(defn-async f [] {loop})\n(await (f))"));

    [Fact]
    public void A_loop_in_an_async_function_that_has_nothing_to_await_is_not_made_async()
    {
        const string source = "(defn-async f [] (await (go 1)) (macroexpand-1 '(loop [i 0] (recur i))))\n(await (f))";

        Assert.DoesNotContain("fn-async", Eval(source));
    }

    [Theory]
    [InlineData("n (again (+ total n))")]
    [InlineData("n (recur (+ total n))")]
    public void Recur_in_a_receive_clause_of_an_async_function_goes_round_it(string clause)
    {
        using var evaluator = new Evaluator();
        var result = evaluator.EvalAll(
            Again + $$"""
            (defn-async total-of [total]
              (receive :stop total
                       {{clause}}))
            (def answer (atom nil))
            (def p (spawn (fn-async [] (reset! answer (await (total-of 0))))))
            (doseq [i (range 20000)] (send p 1))
            (send p :stop)
            (await (wait-exit p))
            @answer
            """);

        Assert.Equal("20000", result.ToSyntax());
    }
}
