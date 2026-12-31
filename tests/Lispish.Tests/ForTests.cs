using Lispish;

namespace Lispish.Tests;

/// <summary>for and doseq take several bindings, with :when, :let and :while, as in Clojure.</summary>
public class ForTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(for [x [1 2 3]] (* x x))", "(1 4 9)")]
    [InlineData("(for [x [1 2] y [:a :b]] [x y])", "([1 :a] [1 :b] [2 :a] [2 :b])")]
    [InlineData("(for [x (range 6) :when (even? x)] x)", "(0 2 4)")]
    [InlineData("(for [x (range) :while (< x 3)] x)", "(0 1 2)")]
    [InlineData("(for [x [1 2 3] :let [y (* x 10)] :when (> y 10)] y)", "(20 30)")]
    [InlineData("(for [x [1 2 3] y (range x) :while (< y 1)] [x y])", "([1 0] [2 0] [3 0])")]
    [InlineData("(for [[k v] {:a 1}] v)", "(1)")]
    [InlineData("(for [x []] x)", "()")]
    [InlineData("(for [x nil] x)", "()")]
    [InlineData("(for [x [1 2] y x] y)", "error")]
    [InlineData("(take 3 (for [x (range) y [0 1]] [x y]))", "([0 0] [0 1] [1 0])")]
    [InlineData("(count (for [x (range 100000)] x))", "100000")]
    [InlineData("(first (for [x (range) :when (> x 100000)] x))", "100001")]
    [InlineData("(count (mapcat (fn [x] [x]) (range 100000)))", "100000")]
    public void For_gives_a_lazy_sequence(string source, string expected)
    {
        if (expected == "error") Assert.Throws<EvalException>(() => Eval(source));
        else Assert.Equal(expected, Eval(source));
    }

    [Theory]
    [InlineData("(for [x [1 2] y [3 4]] (swap! out conj (+ x y)))", "[4 5 5 6]")]
    [InlineData("(for [x [1 2 3] :when (odd? x)] (swap! out conj x))", "[1 3]")]
    [InlineData("(for [x (range) :while (< x 3)] (swap! out conj x))", "[0 1 2]")]
    [InlineData("(for [x [1 2] :let [y (inc x)]] (swap! out conj y))", "[2 3]")]
    [InlineData("(for [x [1 2] y (range) :while (< y x)] (swap! out conj [x y]))", "[[1 0] [2 0] [2 1]]")]
    [InlineData("(for [x (range 100000) :when (= x 99999)] (swap! out conj x))", "[99999]")]
    public void Doseq_takes_the_same_bindings(string loop, string expected)
    {
        var source = $"(def out (atom []))\n(def result {loop.Replace("(for ", "(doseq ")})\n(list result @out)";
        Assert.Equal($"(nil {expected})", Eval(source));
    }

    [Fact]
    public void Doseq_can_await_in_a_nested_loop() => Assert.Equal("[2 3 3 4]", Eval("""
        (def out (atom []))
        (defn-async f [] (doseq [x [1 2] y [1 2] :when (await (go true))] (swap! out conj (await (go (+ x y))))))
        (await (f))
        @out
        """));

    [Theory]
    [InlineData("(for x x)", "vector")]
    [InlineData("(for [x] x)", "for")]
    [InlineData("(for [:when true x [1]] x)", ":when")]
    [InlineData("(for [x [1] :unless true] x)", ":unless")]
    [InlineData("(for [x [1] :let y] x)", ":let")]
    [InlineData("(for [x [1]] x x)", "for")]
    [InlineData("(for [x 5] x)", "for")]
    [InlineData("(doseq [x] x)", "doseq")]
    public void Mistakes_are_reported(string source, string expected) =>
        Assert.Contains(expected, Assert.Throws<EvalException>(() => Eval($"(count {source})")).Message);

    [Fact]
    public void Check_knows_the_names_that_bindings_make()
    {
        using var folder = new ScriptFolder();
        folder.Write("app.lsp", """
            (for [x [1] :let [y x] :when (pos? y) [a b] [[x y]] :while (pos? a)] (list a b x y))
            (doseq [x [1] :let [{:keys [z]} x] y [z] :when y] (println y z))
            (loop [a 1 b (+ a 1)] (when (< b 0) (recur a b)))
            """);
        var errors = new StringWriter();

        var code = Check.Run(Path.Combine(folder.Path, "app.lsp"), new StringWriter(), errors);

        Assert.True(code == 0, folder.Said(errors));
    }

    [Fact]
    public void Completion_offers_the_names_of_the_bindings()
    {
        using var evaluator = new Evaluator();
        const string source = "(for [alpha [1] :let [alto alpha]] (al";

        var found = new Completer(evaluator).Complete(source, source.Length);

        Assert.Contains("alpha", found.Items);
        Assert.Contains("alto", found.Items);
    }
}
