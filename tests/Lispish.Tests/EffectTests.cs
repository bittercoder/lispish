namespace Lispish.Tests;

/// <summary>What a function does besides giving a result, as <c>effect-of</c> and <c>(declare pure)</c> tell it.</summary>
public sealed class EffectTests
{
    private static string Value(string code)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(code).ToSyntax();
    }

    private static string Fails(string code)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(code)).Detail;
    }

    [Theory]
    [InlineData("(defn f [x] (+ x 1))", ":pure")]
    [InlineData("(defn f [x] (let [y (* x x)] (if (> y 1) (str \"a\" y) nil)))", ":pure")]
    [InlineData("(defn f [x] (when (string? x) (count x)))", ":pure")]
    [InlineData("(defn f [x] (cond (< x 0) (- x) :else x))", ":pure")]
    [InlineData("(defn f [{:keys [a b]}] (and a (or b (:c a))))", ":pure")]
    [InlineData("(defn f [x] (-> x inc str))", ":pure")]
    [InlineData("(defn f [n] (if (zero? n) 1 (* n (f (dec n)))))", ":pure")]
    [InlineData("(defn f [n] (loop [i 0] (if (< i n) (recur (inc i)) i)))", ":pure")]
    [InlineData("(def a (atom 1)) (defn f [] (+ @a 1))", ":reads")]
    [InlineData("(defn f [x] (println x))", ":effects")]
    [InlineData("(def a (atom 1)) (defn f [] (swap! a inc))", ":effects")]
    [InlineData("(defn g [x] (println x)) (defn f [x] (g x))", ":effects")]
    [InlineData("(defn f [x] (System.IO.File:ReadAllText x))", ":unknown")]
    [InlineData("(defn f [x] (.Clear x))", ":unknown")]
    [InlineData("(defn f [g x] (g x))", ":unknown")]
    [InlineData("(defn f [xs] (map inc xs))", ":unknown")]
    [InlineData("(defn f [x] (nothing x))", ":unknown")]
    [InlineData("(defmacro m [x] x) (defn f [x] (m x))", ":unknown")]
    [InlineData("(defn f [x] (number? x))  (defmethod number? [(x string)] (println x) true)", ":effects")]
    public void The_effect_of_a_function_is_worked_out(string code, string effect) =>
        Assert.Equal(effect, Value(code + " (:effect (effect-of f))"));

    [Fact]
    public void The_calls_that_make_it_so_are_named() =>
        Assert.Equal("((f calls g) (g calls println))",
            Value("(defn g [x] (println x)) (defn f [x] (g x)) (:because (effect-of f))"));

    [Fact]
    public void Redefining_a_function_changes_its_callers() =>
        Assert.Equal(":effects", Value("(defn g [] 1) (defn f [] (g)) (defn g [] (println 1)) (:effect (effect-of f))"));

    [Fact]
    public void Effect_of_runs_nothing() =>
        Assert.Equal("0", Value("(def a (atom 0)) (defn f [] (swap! a inc)) (effect-of f) (effect-of (fn [] (f))) @a"));

    [Fact]
    public void The_signature_record_has_the_effect() =>
        Assert.Equal(":pure", Value("(defn f [x] x) (:effect (first (signature f)))"));

    [Theory]
    [InlineData("(defn f [x] (declare pure) (+ x 1)) (f 1)", "2")]
    [InlineData("(defn f [x] (declare pure) (if (zero? x) 0 (g (dec x)))) (defn g [x] (f x)) (f 2)", "0")]
    public void A_function_that_is_pure_may_declare_it(string code, string value) => Assert.Equal(value, Value(code));

    [Theory]
    [InlineData("(defn f [x] (declare pure) (println x))", "f: declared pure, but calls println")]
    [InlineData("(defn g [x] (println x)) (defn f [x] (declare pure) (g x))", "f: declared pure, but calls g, which calls println")]
    [InlineData("(defn f [x] (declare pure) (System.IO.File:ReadAllText x))", "f: declared pure, but calls System.IO.File:ReadAllText")]
    public void One_that_is_not_names_the_call(string code, string message) => Assert.Equal(message, Fails(code));
}
