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
    [InlineData("(loop [[x & more] [1 2 3] sum 0] (if x (recur more (+ sum x)) sum))", "6")]
    [InlineData("(loop [i 0] (cond (< i 3) (recur (inc i)) :else i))", "3")]
    [InlineData("(loop [i 0] (when (< i 100000) (recur (inc i))))", "nil")]
    [InlineData("(loop [i 0 n 0] (if (< i 3) (recur (inc i) (+ n (loop [j 0] (if (< j i) (recur (inc j)) j)))) n))", "3")]
    [InlineData("(defn f [n] (if (pos? n) (recur (dec n)) :done))\n(f 100000)", ":done")]
    [InlineData("((fn [n acc] (if (pos? n) (recur (dec n) (conj acc n)) acc)) 3 [])", "[3 2 1]")]
    [InlineData("(defn f [n & more] (if (pos? n) (recur (dec n) (conj more n)) more))\n(f 2 9)", "(1 2 9)")]
    [InlineData("(defn f [[x & xs] n] (if x (recur xs (inc n)) n))\n(f [1 2 3] 0)", "3")]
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
}
