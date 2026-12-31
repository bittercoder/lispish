using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>Conditions that have to be true or false, ??, some?, and results that are not to be used.</summary>
public sealed class ConditionTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private static Diagnostic Ran(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(source)).Diagnostic;
    }

    private static List<Diagnostic> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code is "wrong-type").Select(f => f.Whole!)
    ];

    [Theory]
    [InlineData("(if \"a\" 1 2)")]
    [InlineData("(if nil 1 2)")]
    [InlineData("(when 0 1)")]
    [InlineData("(unless nil 1)")]
    [InlineData("(cond nil 1 true 2)")]
    [InlineData("(cond false 1 :default 2)")]
    [InlineData("(and 1 true)")]
    [InlineData("(and true nil false)")]
    [InlineData("(or nil true)")]
    [InlineData("(and true 1)")]
    [InlineData("(not nil)")]
    [InlineData("(while nil 1)")]
    [InlineData("(for [x [1] :when x] x)")]
    [InlineData("(doseq [x [1] :while x] x)")]
    [InlineData("(vec (for [x [1] :when x] x))")]
    public void A_condition_that_is_not_a_boolean_is_an_error(string source) =>
        Assert.Equal("Condition is not a Boolean", Ran(source).Title);

    [Theory]
    [InlineData("(filter identity [1])")]
    [InlineData("(vec (remove identity [1]))")]
    [InlineData("(every? identity [1])")]
    [InlineData("(vec (take-while identity [1]))")]
    public void A_predicate_has_to_give_a_boolean(string source) =>
        Assert.Equal("Condition is not a Boolean", Ran(source.StartsWith("(filter", StringComparison.Ordinal) ? $"(vec {source})" : source).Title);

    [Theory]
    [InlineData("(cond false 1 :else 2)", "2")]
    [InlineData("(and)", "true")]
    [InlineData("(or)", "false")]
    [InlineData("(and true false)", "false")]
    [InlineData("(or false true)", "true")]
    [InlineData("(?? nil 8080)", "8080")]
    [InlineData("(?? false true)", "false")]
    [InlineData("(?? nil nil 3 (throw \"not reached\"))", "3")]
    [InlineData("(?? nil)", "nil")]
    [InlineData("(some? nil)", "false")]
    [InlineData("(some? false)", "true")]
    [InlineData("(if-let [x false] x :none)", "false")]
    [InlineData("(if-let [x nil] x :none)", ":none")]
    [InlineData("(when-let [x false] :bound)", ":bound")]
    [InlineData("(when-let [x nil] :bound)", "nil")]
    [InlineData("(some (fn [x] (get {:b 2} x)) [:a :b])", "2")]
    public void Absence_is_asked_about_by_name(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void The_error_says_to_ask_with_some()
    {
        var error = Ran("(def coupon \"X1\")\n(if coupon 1 2)");
        Assert.Equal(2, error.Primary!.At.Line);
        Assert.Equal(5, error.Primary.At.Column);
        Assert.Equal("this is a String", error.Primary.Text);
        Assert.Equal("To ask whether there is a value, write (some? coupon).", error.Hint);
    }

    [Theory]
    [InlineData("(if \"a\" 1 2)")]
    [InlineData("(when nil 1)")]
    [InlineData("(cond true 1 0 2)")]
    [InlineData("(or nil true)")]
    [InlineData("(not 1)")]
    [InlineData("(for [x [1] :when 1] x)")]
    [InlineData("(defn f [(s :type String)] (if s 1 2))")]
    [InlineData("(defn f [(s :type (or String nil))] (when s 2))")]
    [InlineData("(def x (println \"hi\"))")]
    public void Check_finds_it_before_running(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(defn f [(s :type (or Boolean nil))] (if s 1 2))")]
    [InlineData("(defn f [(s :type Boolean)] (if s 1 2))")]
    [InlineData("(defn f [s] (cond s 1 :else 2))")]
    [InlineData("(defn println [] 1)\n(def x (println))")]
    [InlineData("(def (flag :type Any) 1)\n(if flag 1 2)")]
    public void Check_says_nothing_where_it_may_be_one(string source) => Assert.Empty(Found(source));

    [Fact]
    public void A_result_that_is_not_to_be_used_cannot_be_bound() =>
        Assert.Equal("No result to use", Ran("(def x (println \"hi\"))").Title);
}
