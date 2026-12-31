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
    [InlineData("(defn f [xs] (map inc xs))", ":pure")]
    [InlineData("(defn f [xs] (reduce + 0 (filter even? (map (fn [x] (* x x)) xs))))", ":pure")]
    [InlineData("(defn f [xs] (map :a xs))", ":pure")]
    [InlineData("(defn f [xs] (map println xs))", ":effects")]
    [InlineData("(defn f [xs] (every? (fn [x] (println x) true) xs))", ":effects")]
    [InlineData("(defn f [xs] (for [x xs] (println x)))", ":effects")]
    [InlineData("(defn f [xs] (map (System.IO.File:Exists \"a\") xs))", ":unknown")]
    [InlineData("(defn f [xs] (map (comp inc inc) xs))", ":unknown")]
    [InlineData("(defn f [xs] (map map xs))", ":unknown")]
    [InlineData("(defn all [g xs] (map g xs)) (defn f [xs] (all inc xs))", ":pure")]
    [InlineData("(defn all [g xs] (map g xs)) (defn f [xs] (all println xs))", ":effects")]
    [InlineData("(defn twice [g x] (g (g x))) (defn mid [h x] (twice h x)) (defn f [x] (mid println x))", ":effects")]
    [InlineData("(defn r [g n] (g n) (if (> n 0) (r println (dec n)) n)) (defn f [] (r inc 3))", ":effects")]
    [InlineData("(defn f [g] (let [h (first g)] (h)))", ":unknown")]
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

    [Theory]
    [InlineData("map", "(f)")]
    [InlineData("reduce", "(f)")]
    [InlineData("inc", "()")]
    public void A_function_that_is_given_one_has_its_effect(string name, string given) =>
        Assert.Equal($"[:pure {given}]", Value($"(let [found (effect-of {name})] [(:effect found) (:of found)])"));

    [Fact]
    public void One_of_the_program_names_what_it_is_given() =>
        Assert.Equal("(g)", Value("(defn all [g xs] (declare pure) (map g xs)) (:of (effect-of all))"));

    [Theory]
    [InlineData("(defn f [x] (format true \"~a\" x))", ":unknown")]
    [InlineData("(defn f [{:keys [a] :or {a (println 1)}}] a)", ":effects")]
    [InlineData("(defn f [m] (let [{:keys [a] :or {a (println 1)}} m] a))", ":effects")]
    [InlineData("(defn f [x] (pad-left x 1000000000))", ":unknown")]
    public void What_is_hidden_in_a_call_is_found(string code, string effect) =>
        Assert.Equal(effect, Value(code + " (:effect (effect-of f))"));

    [Fact]
    public void A_function_that_replaces_another_may_call_itself_and_be_pure() =>
        Assert.Equal("0", Value("(defn f [n] (println n)) (defn f [n] (declare pure) (if (zero? n) 0 (f (dec n)))) (f 2)"));

    [Fact]
    public void Many_paths_through_the_same_functions_are_followed_once()
    {
        var code = "(defn f0 [x] x) " + string.Concat(Enumerable.Range(1, 40).Select(i => $"(defn f{i} [x] (f{i - 1} x) (f{i - 1} x)) "));
        Assert.Equal(":pure", Value(code + "(:effect (effect-of f40))"));
    }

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
