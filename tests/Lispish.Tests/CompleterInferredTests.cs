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
    [InlineData("(for [s [\"a\" \"b\"]] (s.Le|))")]
    [InlineData("(map (fn [s] (s.Le|)) [\"a\"])")]
    [InlineData("(match \"a\" s (s.Le|")]
    public void A_local_is_completed_by_the_type_worked_out_for_it(string source) => Assert.Contains("Length", Complete(source));
}
