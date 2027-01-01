namespace Lispish.LanguageServer.Tests;

public class MayBeNilTests
{
    private const string Takes = "(defn take-text [(s :type String)] :returns String s)\n";

    private static IReadOnlyList<Finding> Found(string text, bool strict = true) =>
        new Checker(() => new Evaluator(), strict: strict).CheckText(Takes + text);

    [Theory]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (take-text x))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns String x)")]
    [InlineData("(defn f [(x :type (or (List String) nil))] :returns (List String) (cons \"a\" x) x)")]
    [InlineData("(defn f [(x :type (List (or String nil)))] :returns (List String) x)")]
    [InlineData("(defn f [(x :type (or Boolean nil))] :returns String (if x \"a\" \"b\"))")]
    [InlineData("(defrecord Note [(text :type String)])\n(defn f [(n :type (or Note nil))] :returns String (take-text (:text n)))")]
    public void Strict_mode_reports_a_value_that_may_be_nil_under_its_own_code(string text) =>
        Assert.Equal("may-be-nil", Assert.Single(Found(text)).Code);

    [Theory]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (take-text x))")]
    [InlineData("(defn f [(x :type (or Integer nil))] :returns Integer (+ x 1))")]
    public void Without_strict_mode_nothing_is_said_of_it(string text) => Assert.Empty(Found(text, strict: false));

    [Theory]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (take-text (?? x \"\")))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (if (some? x) (take-text x) \"\"))")]
    [InlineData("(defn f [(x :type (or String nil))] :returns String (if-let [y x] (take-text y) \"\"))")]
    public void What_has_been_tested_is_not_reported(string text) => Assert.Empty(Found(text));

    [Theory]
    [InlineData("(defn f [(xs :type (List String)) ] :returns String (loop [x (first xs) done false] (if done (take-text x) (recur nil true))))")]
    [InlineData("(defn f [(xs :type (List (List (or String nil))))] :returns (List String) (cons \"a\" (first xs)))")]
    public void A_nil_that_a_lookup_does_not_account_for_is_reported(string text) =>
        Assert.Contains(Found(text), found => found.Code == "may-be-nil");

    [Theory]
    [InlineData("(defn f [(xs :type (List String))] :returns String (take-text (first xs)))")]
    [InlineData("(defn f [(xs :type (List String))] :returns String (let [a (nth 0 xs)] (take-text a)))")]
    [InlineData("(defn f [(xs :type (List String))] :returns String (second xs))")]
    public void The_nil_of_a_lookup_has_a_code_of_its_own(string text) =>
        Assert.Equal("nil-lookup", Assert.Single(Found(text)).Code);

    [Theory]
    [InlineData("(defunion Expr<T> (lit (value :type T)))\n(defn run<T> [(e :type (Expr T))] :returns Integer 1)\n(defn f [(e :type (Expr Integer))] :returns Integer (run e))")]
    public void A_type_that_only_is_not_wholly_known_is_not_taken_to_be_nil(string text) =>
        Assert.DoesNotContain(Found(text), found => found.Code == "may-be-nil");
}
