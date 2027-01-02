using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode knows of the names that a pattern binds and a guard tests.</summary>
public sealed class StrictPatternNameTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", "(language :types :strict)\n" + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(x :type Any)] :returns String (match x y :when (string? y) y _ \"\"))")]
    [InlineData("(defn f [(x :type Any)] :returns String (match x _ :when (string? x) x _ \"\"))")]
    [InlineData("(defn f [(x :type Any)] :returns String (match x y :when (and (string? y) (> 1 0)) y _ \"\"))")]
    [InlineData("(defn f [(x :type Any)] :returns (or String Keyword) (match x y :when (or (string? y) (keyword? y)) y _ \"\"))")]
    [InlineData("(defn word? [v] (string? v))\n(defn f [(x :type Any)] :returns String (match x y :when (word? y) y _ \"\"))")]
    [InlineData("(defn f [(x :type Any)] :returns String (match (list x) (list y) :when (string? y) y _ \"\"))")]
    [InlineData("(defn f [] :returns String (receive y :when (string? y) y _ \"\"))")]
    public void A_guard_narrows_its_clause(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [(x :type Any)] :returns Integer (match x y :when (string? y) (need y) _ 0))")]
    [InlineData("(defn f [] :returns Integer (receive y :when (string? y) (need y) _ 0))")]
    public void A_name_that_a_guard_narrows_is_judged(string source) =>
        Assert.Contains(Found("(defn need [(n :type Integer)] :returns Integer n)\n" + source), f => f.Code == "wrong-type");

    [Fact]
    public void A_guard_says_nothing_of_the_clauses_after_it() =>
        Assert.NotEmpty(Found(
            "(defn need [(s :type String)] :returns String s)\n(defn f [(x :type (or String nil))] :returns String (match x y :when (nil? y) \"\" z (need z)))"));

    [Theory]
    [InlineData("(defn f [] :returns Integer (let [{:keys [name age]} {:name \"Ada\" :age 36}] (+ age (count name))))")]
    [InlineData("(def m {:name \"Ada\" :age 36})\n(defn f [] :returns Integer (let [{n :age} m] (+ n 1)))")]
    [InlineData("(defn f [] :returns Integer (let [{:strs [age]} {\"name\" \"Ada\" \"age\" 36}] (+ age 1)))")]
    [InlineData("(defn f [] :returns Integer (let [{:keys [age] :or {age \"?\"}} {:name \"Ada\" :age 36}] (+ age 1)))")]
    [InlineData("(defn f [] :returns Integer (let [{:keys [age] :or {age 1}} {:name \"Ada\"}] (+ age 1)))")]
    [InlineData("(defn f [] :returns Integer (let [{{:keys [age]} :who} {:who {:age 36} :id \"a\"}] (+ age 1)))")]
    public void A_written_map_is_taken_apart_key_by_key(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(let [{:keys [name]} {:name \"Ada\" :age 36}] (need name))")]
    [InlineData("(let [{:strs [name]} {\"name\" \"Ada\" \"age\" 36}] (need name))")]
    [InlineData("(let [{:keys [nick]} {:age 36}] (need nick))")]
    [InlineData("(let [{:keys [nick] :or {nick \"x\"}} {:age 36}] (need nick))")]
    public void A_value_of_a_key_that_does_not_fit_is_reported(string body) =>
        Assert.Contains(Found("(defn need [(n :type Integer)] :returns Integer n)\n(defn f [] :returns Integer " + body + ")"),
            f => f.Code == "wrong-type");

    [Fact]
    public void A_key_that_is_not_written_out_may_be_the_one_asked_for() =>
        Assert.DoesNotContain(
            Found("(defn need [(n :type Integer)] :returns Integer n)\n(defn f [(k :type Keyword)] :returns Integer (let [{:keys [nick]} {k 36}] (need nick)))"),
            f => f.Code == "wrong-type");

    [Theory]
    [InlineData("(def k :age)\n(defn f [] :returns Integer (let [{n k} {:age 36}] (need n)))")]
    [InlineData("(defn f [] :returns Integer (let [{:keys [nick]} {:age 36}] (need (?? nick 0))))")]
    [InlineData("(defn f [] :returns Integer (let [{:keys [nick]} {:age 36}] (if (some? nick) (need nick) 0)))")]
    public void A_missing_or_worked_out_key_is_not_reported_where_it_cannot_fail(string source) =>
        Assert.DoesNotContain(Found("(defn need [(n :type Integer)] :returns Integer n)\n" + source), f => f.Code == "wrong-type" || f.Code == "strict" && f.Message.Contains("nil"));

    [Fact]
    public void A_local_map_that_is_assigned_is_not_read_as_it_was_written() =>
        Assert.DoesNotContain(
            Found("(defn need [(n :type Integer)] :returns Integer n)\n(defn f [] :returns Integer (let [m {:a 1}] (set! m {:b 2}) (let [{:keys [b]} m] (need b))))"),
            f => f.Code == "wrong-type");

    [Theory]
    [InlineData("(import (System Uri))\n(defn f [(x :type Any)] :returns Integer (match x (Uri _ :Port p) (+ p 1) _ 0))")]
    [InlineData("(import System.Uri :as Address)\n(defn f [(x :type Any)] :returns Integer (match x (Address _ :Port p) (+ p 1) _ 0))")]
    [InlineData("(import (System Uri))\n(defn host [(u :type Uri)] :returns String (.Host u))\n(defn f [(x :type Any)] :returns String (match x (Uri u) (host u) _ \"\"))")]
    public void A_pattern_may_use_an_imported_name(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(import (System Uri))\n(defn need [(s :type String)] :returns String s)\n(defn f [(x :type Any)] :returns String (match x (Uri _ :Port p) (need p) _ \"\"))")]
    [InlineData("(import System.Uri :as Address)\n(defn need [(s :type String)] :returns String s)\n(defn f [(x :type Any)] :returns String (match x (Address u) (need u) _ \"\"))")]
    public void A_name_bound_by_an_imported_type_is_judged(string source) =>
        Assert.Contains(Found(source), f => f.Code == "wrong-type");
}
