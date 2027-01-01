using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>Values whose types strict mode works out rather than asks for.</summary>
public sealed class StrictKnownValueTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", "(language :types :strict)\n" + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(def m {:a 1 :b \"x\"})\n(println (+ 1 (:a m)))")]
    [InlineData("(def m {:a 1 :b \"x\"})\n(println (+ 1 (get m :a)))")]
    [InlineData("(println (+ 1 (get {\"k\" 1} \"k\")))")]
    [InlineData("(defn f [(x :type Any)] :returns Integer (match x (String _ :Length n) (+ n 1) _ 0))")]
    [InlineData("(defn f [(x :type Any)] :returns Integer (match x (System.Uri _ :Port p) (+ p 1) _ 0))")]
    [InlineData("(defn boom [] :returns Integer 1)\n(defn a [] (wait-exit (spawn boom)))")]
    [InlineData("(defn boom [] :returns Integer 1)\n(defn b [] (spawn-monitor boom))")]
    public void The_type_is_known(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(def m {:a 1 :b \"x\"})\n(println (+ 1 (:b m)))")]
    [InlineData("(def m {:a 1 :b \"x\"})\n(println (+ 1 (:a (assoc m :a \"y\"))))")]
    [InlineData("(def m {:a {:a \"x\"} :b {:a \"y\"}})\n(doseq [[k v] m] (println (+ 1 (:a v))))")]
    public void A_value_that_does_not_fit_is_still_reported(string source) => Assert.NotEmpty(Found(source));
}
