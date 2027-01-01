using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check knows of a union after a test, in both branches, and of a key that only some of its cases have.</summary>
[LooseByDefault]
public sealed class UnionNarrowingTests
{
    private const string Types = """
        (language :types :strict)
        (defunion Result<A> (ok (v :type A)) (err (why :type String)))
        (deftype Email (where String (fn [s] true) "an address"))
        (defenum Colour :red :green)
        (defunion Shape (circle (name :type String) (r :type Integer)) (square (name :type Keyword) (side :type Integer)) (dot))
        (defn text [(s :type String)] :returns Integer 1)
        (defn number [(n :type Integer)] :returns Integer 1)
        (defn word [(k :type Keyword)] :returns Integer 1)
        (defn good [(r :type ok)] :returns Integer 1)
        (defn bad [(r :type err)] :returns Integer 1)

        """;

    private static List<string> Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Types + source)
            .Where(f => f.Severity == 1).Select(f => f.Whole?.Text ?? f.Message)];

    private static string In(string parameter, string body) => $"(defn f [{parameter}] :returns Any {body})";

    private const string R = "(r :type (Result Integer))";
    private const string Either = "(x :type (or String Integer))";
    private const string Mode = "(m :type (one-of :on :off))";

    [Theory]
    [InlineData(R, "(if (ok? r) (good r) (bad r))")]
    [InlineData(R, "(if (not (ok? r)) (bad r) (good r))")]
    [InlineData(R, "(cond (ok? r) (number (:v r)) :else (text (:why r)))")]
    [InlineData(R, "(when (not (err? r)) (number (:v r)))")]
    [InlineData(R, "(unless (ok? r) (text (:why r)))")]
    [InlineData(R, "(and (not (ok? r)) (bad r))")]
    [InlineData(R, "(or (ok? r) (bad r))")]
    [InlineData(R, "(if (matches? ok r) (good r) (bad r))")]
    [InlineData(R, "(match r (ok v) (good r) _ (bad r))")]
    [InlineData(R, "(match r (ok v) 1 other (bad other))")]
    [InlineData(R, "(if (ok? r) 1 (let [e r] (bad e)))")]
    [InlineData("(s :type Shape)", "(if (dot? s) 0 (number (if (circle? s) (:r s) (:side s))))")]
    [InlineData("(s :type Shape)", "(if (or (circle? s) (square? s)) (:name s) nil)")]
    [InlineData("(s :type Shape)", "(if (and (not (circle? s)) (not (square? s))) 0 (:name s))")]
    [InlineData(Either, "(if (string? x) (text x) (number x))")]
    [InlineData(Either, "(if (integer? x) (number x) (text x))")]
    [InlineData(Either, "(if (matches? String x) (text x) (number x))")]
    [InlineData("(x :type (or String nil))", "(if (= x nil) 0 (text x))")]
    [InlineData("(x :type (or String Integer nil))", "(if (or (nil? x) (string? x)) 0 (number x))")]
    [InlineData(Mode, "(if (= m :on) 1 (match m :off 2))")]
    [InlineData(Mode, "(if (/= m :on) (match m :off 2) 1)")]
    [InlineData(Mode, "(match m :on 1 other (match other :off 2))")]
    [InlineData("(x :type (or String nil))", "(if (not= x nil) (text x) 0)")]
    [InlineData("(x :type (or Email Integer))", "(if (string? x) 1 (number x))")]
    [InlineData("(c :type Colour)", "(if (= c :Red) (match c :red 1) 0)")]
    [InlineData("(b :type Boolean)", "(if (= b true) 1 (match b false 2))")]
    public void A_test_says_something_in_both_branches(string parameter, string body) =>
        Assert.Empty(Errors(In(parameter, body)));

    [Theory]
    [InlineData(R, "(if (ok? r) 1 (good r))", "err")]
    [InlineData(Either, "(if (string? x) 1 (text x))", "Integer")]
    [InlineData(Either, "(if (= x \"a\") (number x) 1)", "String")]
    [InlineData(Mode, "(if (keyword? m) (match m :on 1) 2)", ":off")]
    public void What_is_left_is_judged(string parameter, string body, string said) =>
        Assert.Contains(said, Assert.Single(Errors(In(parameter, body))));

    [Fact]
    public void A_key_that_every_case_has_holds_any_of_their_types()
    {
        var said = Assert.Single(Errors(In("(s :type Shape)", "(if (dot? s) 0 (number (:name s)))")));
        Assert.Contains("(or String Keyword)", said);
    }

    [Theory]
    [InlineData(R, "(:v r)", "err", ":v")]
    [InlineData("(s :type Shape)", "(:name s)", "dot", ":name")]
    [InlineData(R, "(map :v [r])", "err", ":v")]
    [InlineData(R, "(if (ok? r) 1 (:v r))", "err", ":v")]
    public void Strict_refuses_a_key_that_a_case_lacks(string parameter, string body, string lacking, string key)
    {
        var said = Assert.Single(Errors(In(parameter, body)));
        Assert.Contains(lacking, said);
        Assert.Contains(key, said);
    }

    [Theory]
    [InlineData("(:v r)", 0)]
    [InlineData("(:nope r)", 1)]
    [InlineData("(if (ok? r) 1 (:v r))", 1)]
    public void Without_strict_only_a_key_that_nothing_has_is_said(string body, int count) =>
        Assert.Equal(count, Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Types.Replace("(language :types :strict)", "") + In(R, body)).Count(f => f.Severity == 1));
}
