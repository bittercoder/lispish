namespace Lispish.Tests;

// Members are completed from the type that inference works out, in code that is closed and code that is not.
public class CompleterInferredTests
{
    private static IReadOnlyList<string> Complete(string source)
    {
        using var evaluator = new Evaluator();
        var cursor = source.IndexOf('|');
        return new Completer(evaluator).Complete(source.Remove(cursor, 1), cursor).Items;
    }

    [Theory]
    [InlineData("(let [s (if true \"a\" \"b\")] (s.Le|")]
    [InlineData("(let [s (if true \"a\" \"b\")] (s.Le|))")]
    [InlineData("(defn f [] \"a\")\n(let [s (f)] (s.Le|")]
    [InlineData("(defn f [] \"a\")\n(let [s (f)] (s.Le|))")]
    [InlineData("(defn f [(x :type (or String nil))] (if (some? x) (x.Le|")]
    [InlineData("(defn f [(x :type (or String nil))] (if (some? x) (x.Le|) nil))")]
    [InlineData("(for [s [\"a\" \"b\"]] (s.Le|")]
    [InlineData("(defclass C (method M [this (s string)] void (s.Le|")]
    [InlineData("(defrecord r [(a :type String)] (:members (method M [this] void (let [s (:a this)] (s.Le|")]
    [InlineData("(for [s [\"a\" \"b\"]] (s.Le|))")]
    [InlineData("(map (fn [s] (s.Le|)) [\"a\"])")]
    [InlineData("(match \"a\" s (s.Le|")]
    [InlineData("(defn a [] (foo ])\n(let [s \"a\"] (s.Le|")]
    [InlineData("(let [s \"a\"] (let [s 1] s) (s.Le|")]
    [InlineData("(let [s \"a\"] (let [s 1] s) (let [t s.Length] (let [u s] (u.Le|")]
    public void A_local_is_completed_by_the_type_worked_out_for_it(string source) => Assert.Contains("Length", Complete(source));

    [Fact]
    public void A_parameter_is_not_taken_for_a_name_of_the_session()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(def x 1)");
        const string source = "(defn f [(x :type String)] (x.Le";
        Assert.Contains("Length", new Completer(evaluator).Complete(source, source.Length).Items);
    }
}
