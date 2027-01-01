using Lispish.LanguageServer;

namespace Lispish.Tests;

public sealed class SoundnessHoleTests
{
    private static List<string> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code is "wrong-type").Select(f => f.Whole!.Text ?? f.Message)
    ];

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(def (total :type Integer) 0)\n(set! total \"oops\")")]
    [InlineData("(defn f [(x :type Integer)] (set! x \"a\") x)\n(f 1)")]
    [InlineData("(def f (fn [(x :type Integer)] (set! x \"a\") x))\n(f 1)")]
    [InlineData("(def (total :type Integer) 0)\n(defn f [] (set! total \"oops\"))\n(f)")]
    public void Assigning_what_the_declared_type_refuses_is_an_error(string source)
    {
        Assert.Single(Found(source));
        Assert.Throws<EvalException>(() => Run(source));
    }

    [Theory]
    [InlineData("(def (total :type Integer) 0)\n(set! total 5)\ntotal", "5")]
    [InlineData("(defn f [(x :type Integer)] (set! x 2) x)\n(f 1)", "2")]
    [InlineData("(def (total :type Integer) 0)\n(def total \"a\")\n(set! total \"b\")\ntotal", "\"b\"")]
    [InlineData("(def (total :type Integer) 0)\n(defn f [] (def total \"x\") (set! total \"y\") total)\n(f)", "\"y\"")]
    [InlineData("(defn f [(x :type Integer)] (let [x \"a\"] (set! x \"b\") x))\n(f 1)", "\"b\"")]
    [InlineData("(defn f [(x :type Integer)] (def x \"a\") (set! x \"b\") x)\n(f 1)", "\"b\"")]
    public void Assigning_what_fits_or_what_has_no_declared_type_works(string source, string expected)
    {
        Assert.Equal(expected, Run(source));
        Assert.Empty(Found(source));
    }

    [Theory]
    [InlineData("(defn g [(f :type (fn [Integer] String))] (f 1))\n(defn two [a b] \"x\")\n(g two)")]
    [InlineData("(defn g [(f :type (fn [Integer] String))] (f 1))\n(g (fn [a b] \"x\"))")]
    [InlineData("(defn g [(f :type (fn [Integer Integer] String))] (f 1 2))\n(defn one [a] \"x\")\n(g one)")]
    public void A_function_with_the_wrong_number_of_parameters_is_reported(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(defn g [(f :type (fn [Integer] String))] (f 1))\n(defn more [a &optional b] \"x\")\n(g more)")]
    [InlineData("(defn g [(f :type (fn [Integer] String))] (f 1))\n(defn more [& xs] \"x\")\n(g more)")]
    [InlineData("(defn g [(f :type (fn [Integer] String))] (f 1))\n(g str)")]
    [InlineData("(defn g [(f :type (fn [Integer Integer] String))] (f 1 2))\n(define (make a b) (fn [x] x))\n(g make)")]
    [InlineData("(defn g [(f :type (fn [Integer] String))] (f 1))\n(defn k [a &key b] \"x\")\n(g k)")]
    public void A_function_that_takes_the_arguments_is_not_reported(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn bad<A> [(a :type A)] :returns A 1)\n(bad \"x\")")]
    [InlineData("(defn bad<A> [(a :type A)] :returns A \"s\")")]
    [InlineData("(defn bad<A> [(a :type A) (b :type Integer)] :returns A b)")]
    public void A_generic_body_that_returns_something_else_is_reported(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(defn same<A> [(a :type A)] :returns A a)")]
    [InlineData("(defn pick<A> [(a :type A) (b :type A) (c :type Boolean)] :returns A (if c a b))")]
    public void A_generic_body_that_returns_an_A_is_not_reported(string source) => Assert.Empty(Found(source));

    [Fact]
    public void Records_of_one_name_in_two_modules_are_different_types()
    {
        using var folder = new ScriptFolder();
        folder.Write("a.lsp", "(module a (export Order ship))\n(defrecord Order [name])\n(defn ship [(o :type Order)] o)");
        folder.Write("b.lsp", "(module b (export Order))\n(defrecord Order [name])");
        var main = folder.Write("main.lsp",
            "(require \"a.lsp\" :as a)\n(require \"b.lsp\" :as b)\n(a/ship (b/Order \"x\"))\n(a/ship (a/Order \"x\"))");
        var server = Server.ForCheck(() => new Evaluator());
        server.Reach(main);
        var found = Assert.Single(server.Check(main).Findings, f => f.Code == "wrong-type");
        Assert.Contains("b/Order", found.Whole!.Text ?? found.Message);
        Assert.Contains("a/Order", found.Whole!.Text ?? found.Message);
    }
}
