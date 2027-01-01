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
    [InlineData("(->> (list 1 2) (map (fn [x] (* x x))))")]
    [InlineData("(match (list 1 2) (app count 0) 0 (app count n) n)")]
    [InlineData("(map identity (types :with :total))")]
    [InlineData("(map identity (explain Integer \"one\"))")]
    [InlineData("(defn f [(x :type (or Integer String))] :returns Integer (match x (String s) (count s) (Integer n) (+ n 1) :else 0))")]
    [InlineData("(defrecord sq [(s :type Number)]) (defprotocol shape (scale [x (factor :type Number)])) (extend sq shape (scale [x factor] (* factor 2)))")]
    [InlineData("(defn-async later [] :returns Integer 1) (defn-async f [] :returns Integer (let [a (later)] (+ (await a) 1)))")]
    [InlineData("(-> 5 inc ((fn [x] (* x x))))")]
    [InlineData("(defn f [[head & others]] :returns Integer (count others)) (f [1 2])")]
    [InlineData("(defn f [(items :type (List Any))] :returns Integer (match items (list x & more) (count more) :else 0))")]
    [InlineData("(def total (atom 0)) (swap! total (fn [n] (if (> n 0) n 0))) (+ 1 (deref total))")]
    [InlineData("(def total (atom 0)) (swap! total (fn [n] (identity n))) (+ 1 (deref total))")]
    [InlineData("(defn bump [(t :type (TRef Integer))] (dosync (commute! t (fn [n] (+ n 1)))))")]
    [InlineData("(defunion shape (circle r) (square w)) ((fn [s] (match s (circle r) r (square w) w)) (circle 1))")]
    public void Nothing_is_unknown(string program) => Assert.Empty(Found(program));

    [Fact]
    public void A_step_is_not_given_the_arguments_that_are_written() =>
        Assert.DoesNotContain(Found("(-> \"x\" ((fn [a b] (str (count a) b)) 1))"), m => m.Contains("Integer"));

    [Fact]
    public void Arguments_after_optional_are_not_paired_by_place() =>
        Assert.DoesNotContain(Found("((fn [a &optional b c] (count b)) 1 \"two\" 3)"), m => m.Contains("Integer"));

    [Theory]
    [InlineData("(def total (atom 0)) (swap! total (fn [s] (count s)))")]
    [InlineData("((fn [a] (+ a 1)) \"one\")")]
    public void What_does_not_fit_is_still_reported(string program) => Assert.NotEmpty(Found(program));

    private static IEnumerable<string> Found(string program) =>
        new Checker(() => new Evaluator()).CheckText("(language :types :strict)\n" + program)
            .Where(f => f.Severity <= 2).Select(f => f.Message);
}
