using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode follows through await, receive, get, agents and questions about the program.</summary>
public sealed class StrictFollowsTests
{
    private const string Needs = "(language :types :strict)\n(defn need [(x :type Integer)] :returns Integer x)\n"
        + "(defn text [(x :type String)] :returns String x)\n(defunion message (add (n :type Integer)) (stop))\n"
        + "(defn-async one [(n :type Integer)] :returns Integer n)\n";

    private static List<Finding> Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Needs + source).Where(f => f.Severity == 1)];

    [Theory]
    [InlineData("(defn-async f [] :returns Integer (need (await (one 1))))")]
    [InlineData("(defn-async fib [(n :type Integer)] :returns Integer\n"
        + "  (if (< n 2) n (+ (await (fib (- n 1))) (await (fib (- n 2))))))")]
    [InlineData("(defn f [] :returns Integer (receive (add n) (need n) (stop) 0))")]
    [InlineData("(defn f [] :returns Integer (receive (add n) :when (> n 0) (need n) (after 5 0)))")]
    [InlineData("(defn f [(m :type (Map Keyword Integer))] :returns Integer (need (get m :a 0)))")]
    [InlineData("(defn f [(v :type (Vector Integer))] :returns Integer (need (get v 3 0)))")]
    [InlineData("(def total (agent 0))\n(send total + 1)\n(send-off total inc)\n(defn f [] :returns Integer (await total) (need @total))")]
    [InlineData("(def total (agent 0))\n(def other (agent 0))\n(send total + 1)\n(defn f [] :returns Integer (await-for 100 other total) (need @total))")]
    [InlineData("(defn f [(x :type Integer)] :returns (List Map) (check (need x)))")]
    [InlineData("(defn f [] :returns (List Map) (unknowns))")]
    [InlineData("(defn f [] :returns (List Map) (strict-check))")]
    [InlineData("(defn f [] :returns (List Map) (signature need))")]
    public void It_is_followed(string source) => Assert.Empty(Errors(source));

    [Theory]
    [InlineData("(defn-async f [] :returns String (text (await (one 1))))")]
    [InlineData("(defn f [] :returns String (receive (add n) (text n) (stop) \"a\"))")]
    [InlineData("(defn f [(m :type (Map Keyword Integer))] :returns String (text (get m :a 0)))")]
    [InlineData("(def total (agent 0))\n(send total + 1)\n(text @total)")]
    public void What_is_followed_is_checked(string source) => Assert.Equal("wrong-type", Assert.Single(Errors(source)).Code);

    [Theory]
    [InlineData("(def total (agent 0))\n(send total str)\n(text @total)")]
    [InlineData("(def total (agent 0))\n(restart-agent total \"a\")\n(text @total)")]
    [InlineData("(def total (agent 0))\n(defn give [a] :returns Any (send a str))\n(give total)\n(text @total)")]
    [InlineData("(def total (agent 0 :error-handler (fn [a e] (restart-agent a \"reset\"))))\n(send total / 0)\n(text @total)")]
    [InlineData("(def total (agent 0 nil (fn [a e] (restart-agent a \"reset\"))))\n(send total / 0)\n(text @total)")]
    [InlineData("(def page (agent \"\"))\n(send page (fn [_] (System.IO.File:ReadAllTextAsync \"x\")))\n(text @page)")]
    [InlineData("(defn f [(m :type (Map Keyword Integer))] :returns String (text (get m :a \"none\")))")]
    public void What_may_be_something_else_is_not_said_to_be_wrong(string source) =>
        Assert.DoesNotContain(Errors(source), f => f.Code == "wrong-type");
}
