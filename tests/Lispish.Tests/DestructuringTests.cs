using Lispish;

namespace Lispish.Tests;

/// <summary>A vector or map written where a name is bound takes the value apart, as in Clojure.</summary>
public class DestructuringTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(let [[a b] [1 2]] (list b a))", "(2 1)")]
    [InlineData("(let [[a b] '(1)] (list a b))", "(1 nil)")]
    [InlineData("(let [[a & r] [1 2 3]] (list a r))", "(1 (2 3))")]
    [InlineData("(let [[a & r] [1]] r)", "nil")]
    [InlineData("(let [[a b :as all] [1 2 3]] (list a b all))", "(1 2 [1 2 3])")]
    [InlineData("(let [[[a b] c] [[1 2] 3]] (list a b c))", "(1 2 3)")]
    [InlineData("(let [[a b] nil] (list a b))", "(nil nil)")]
    [InlineData("(let [[a b] (map inc (range))] (list a b))", "(1 2)")]
    [InlineData("(let [[a b] \"hi\"] (list a b))", "(\\h \\i)")]
    [InlineData("(let [{:keys [x y]} {:x 1 :y 2}] (list x y))", "(1 2)")]
    [InlineData("(let [{:keys [x y] :or {y 9}} {:x 1}] (list x y))", "(1 9)")]
    [InlineData("(let [{:keys [x] :as m} {:x 1}] (list x m))", "(1 {:x 1})")]
    [InlineData("(let [{n :name [a] :at} {:name \"Ann\" :at [3]}] (list n a))", "(\"Ann\" 3)")]
    [InlineData("(let [{:strs [a]} {\"a\" 1}] a)", "1")]
    [InlineData("(let [{:keys [a]} nil] a)", "nil")]
    [InlineData("(let [p [1 2] [a b] p c (+ a b)] c)", "3")]
    [InlineData("((fn [[a b] c] (list a b c)) [1 2] 3)", "(1 2 3)")]
    [InlineData("((fn [{:keys [a]}] a) {:a 5})", "5")]
    [InlineData("(defn f [[a b] & [c d]] (list a b c d))\n(f [1 2] 3)", "(1 2 3 nil)")]
    [InlineData("(defn f [x & {:keys [a b] :or {b 2}}] (list x a b))\n(f 0 :a 1)", "(0 1 2)")]
    [InlineData("(defn f \"Doc.\" [[a]] a)\n(f [7])", "7")]
    [InlineData("(defn f [[_ a] [_ b]] (+ a b))\n(f [0 1] [0 2])", "3")]
    [InlineData("(map (fn [[k v]] v) {:a 1})", "(1)")]
    [InlineData("(defn-async f [[a b]] (+ a (await (go b))))\n(await (f [1 2]))", "3")]
    [InlineData("(await ((fn-async [{:keys [a]}] a) {:a 4}))", "4")]
    [InlineData("(defn-async f [] (let [[a b] (await (go [1 2]))] (+ a b)))\n(await (f))", "3")]
    [InlineData("(if-let [[a b] [1 2]] (+ a b) 0)", "3")]
    [InlineData("(when-let [{:keys [a]} {:a 1}] a)", "1")]
    [InlineData("(def out (atom []))\n(doseq [[k v] {:a 1}] (swap! out conj v))\n@out", "[1]")]
    [InlineData("(def n (atom 0))\n(defn f [[a]] a)\n(dotimes [i 100000] (swap! n + (f [1])))\n@n", "100000")]
    public void Patterns_take_values_apart(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(let [[a] 5] a)", "cannot take apart 5")]
    [InlineData("(let [{:keys [a]} 5] a)", "cannot take apart 5")]
    [InlineData("(let [[a &] [1]] a)", "& takes")]
    [InlineData("(let [[a & b c] [1]] a)", "& takes")]
    [InlineData("(let [[a :as] [1]] a)", ":as takes a name")]
    [InlineData("(let [{:kys [a]} {}] a)", ":kys")]
    [InlineData("(let [{:keys a} {}] a)", ":keys takes a vector of names")]
    [InlineData("(let [{:or [a]} {}] 1)", ":or takes a map")]
    [InlineData("(let [[1] [1]] 1)", "expected a name or a pattern")]
    [InlineData("(fn [[a a]] a)", "a is bound twice")]
    public void Mistakes_in_a_pattern_are_reported(string source, string expected) =>
        Assert.Contains(expected, Assert.Throws<EvalException>(() => Eval(source)).Message);

    [Fact]
    public void Check_knows_the_names_that_patterns_bind()
    {
        using var folder = new ScriptFolder();
        folder.Write("app.lsp", """
            (defn f [[a b] {:keys [c] d :d :as m}] (list a b c d m))
            (let [{:keys [e] :or {e 1}} {}] e)
            (if-let [[g] [1]] g 0)
            (doseq [[h i] {:a 1}] (println h i))
            (fn [[j]] j)
            """);
        var (output, errors) = (new StringWriter(), new StringWriter());

        var code = Check.Run(Path.Combine(folder.Path, "app.lsp"), output, errors);

        Assert.True(code == 0, folder.Said(errors));
    }

    [Fact]
    public void Completion_offers_the_names_in_a_pattern()
    {
        using var evaluator = new Evaluator();
        const string source = "(let [{:keys [alpha]} m [alto] v] (al";

        var found = new Completer(evaluator).Complete(source, source.Length);

        Assert.Contains("alpha", found.Items);
        Assert.Contains("alto", found.Items);
    }
}
