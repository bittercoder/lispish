using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>Mistakes that strict mode reports, in places where it once said nothing.</summary>
public sealed class StrictMissedTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn text [(s :type String)] :returns Integer 1)

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [] :returns Integer (try (text 1) (finally (println \"done\"))))")]
    [InlineData("(defn f [] :returns Integer (try 2 (catch System.Exception e (text 1))))")]
    [InlineData("(defn f [] :returns Any (doto (atom 1) (text)))")]
    [InlineData("(defn f [] :returns Any (doto 1 text))")]
    [InlineData("(defn f [] :returns Any (doto \"a\" (println (text 1))))")]
    [InlineData("(defn f [] :returns Any (-> (text 1) str))")]
    [InlineData("(defn f [] :returns Any (->> (text 1) str))")]
    public void A_call_written_directly_in_a_form_is_judged(string source) =>
        Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [] :returns Integer (try (text \"a\") (catch System.Exception e (text \"b\"))))")]
    [InlineData("(defn f [] :returns Any (doto \"a\" (text) text))")]
    [InlineData("(defn f [] :returns Any (-> \"a\" text str))")]
    public void A_right_call_written_directly_in_a_form_is_not_reported(string source) => Assert.Empty(Found(source));

    [Fact]
    public void A_step_of_doto_with_too_many_arguments_is_reported() =>
        Assert.Equal("wrong-arity", Assert.Single(Found("(defn f [] :returns Any (doto \"a\" (text \"b\")))")).Code);

    [Theory]
    [InlineData("(defn f [(x :type Any)] :returns Any (doto x text))")]
    [InlineData("(defn f [x] :returns Any (try (text x) (finally nil)))")]
    public void An_unknown_value_given_there_is_reported(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(defn f [(xs :type (List String))] :returns Integer (text (reduce str xs)))")]
    [InlineData("(defn f [(xs :type (List String))] :returns Integer (text (->> xs (reduce str))))")]
    [InlineData("(defn f [(v :type (Vector String))] :returns Integer (let [[a b c] v] (text c)))")]
    [InlineData("(defn f [(v :type (Vector String))] :returns Integer (let [[[a] b] [v \"b\"]] (text a)))")]
    [InlineData("(defn f [] :returns Integer (let [[a b] [\"a\"]] (text b)))")]
    [InlineData("(defn seen [(s :type (Seq Any))] :returns Integer 1)\n(defn f [v] :returns Integer (let [[a & more] v] (seen more)))")]
    public void A_value_that_may_be_nil_is_reported(string source) => Assert.Single(Found(source));

    [Theory]
    [InlineData("(defn f [] :returns Integer (text (reduce str [\"a\" \"b\"])))")]
    [InlineData("(defn f [] :returns Integer (text (reduce str (list \"a\"))))")]
    [InlineData("(defn f [(t :type (Tuple String String))] :returns Integer (text (reduce str t)))")]
    [InlineData("(defn f [(xs :type (List String))] :returns Integer (text (reduce str \"\" xs)))")]
    [InlineData("(defn f [] :returns Integer (let [[a b] [\"a\" \"b\"]] (text b)))")]
    [InlineData("(defn f [] :returns Integer (let [[a b] (list \"a\" \"b\")] (text b)))")]
    [InlineData("(defn f [(t :type (Tuple String String))] :returns Integer (let [[a b] t] (text b)))")]
    [InlineData("(defn f [(v :type (Vector String))] :returns Integer (match v [a b] (text b) _ 0))")]
    [InlineData("(defn seen [(s :type (Seq Any))] :returns Integer 1)\n(defn f [v] :returns Integer (match v [a & more] (seen more) _ 0))")]
    public void A_value_that_is_surely_there_is_not_reported(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [x] :returns Integer x)")]
    [InlineData("(defn f [(x :type Any)] :returns Integer (if true x 1))")]
    [InlineData("(defn f [x] :returns Integer (let [y x] y))")]
    [InlineData("(defclass Box\n  (method size [this x] Integer x))")]
    [InlineData("(defn-async f [x] :returns Integer x)")]
    [InlineData("(defn f [x] :returns Object x)")]
    public void A_result_of_unknown_type_is_reported(string source) =>
        Assert.Equal("strict", Assert.Single(Found(source)).Code);

    [Theory]
    [InlineData("(defn f [x] :returns Any x)")]
    [InlineData("(defn f [x] :returns Integer (expect Integer x))")]
    [InlineData("(defn f [x] :returns Integer (expect Any x))")]
    [InlineData("(defn-async g [] :returns Integer 1)\n(defn-async f [] :returns Integer (await (g)))")]
    [InlineData("(defn f [] :returns Integer (throw (new System.Exception \"no\")))")]
    public void A_result_that_is_not_in_doubt_is_not_reported(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [] :returns Integer (let [[[a] b] [[\"x\"] [\"y\"]]] (text a)))")]
    [InlineData("(defn f [] :returns nil (doseq [[k v] [[\"a\" \"b\"]]] (text v)))")]
    [InlineData("(defn f [] :returns Integer (text (reduce str #{\"a\"})))")]
    [InlineData("(defn f [] :returns Integer (text (reduce str '(\"a\"))))")]
    [InlineData("(defn f [] :returns System.Text.StringBuilder (doto (new System.Text.StringBuilder) (.Append \"a\")))")]
    [InlineData("(defn-async g [] :returns Integer 1)\n(defn-async f [] :returns Integer (do (println \"x\") (await (g))))")]
    public void Written_data_and_what_doto_gives_are_not_in_doubt(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [x] (.Foo x))", "nothing says what x holds")]
    [InlineData("(defn f [x] (.-Length x))", "nothing says what x holds")]
    [InlineData("(defn f [x] (x.Foo))", "nothing says what x holds")]
    [InlineData("(defn f [x] (?. x Foo))", "nothing says what x holds")]
    [InlineData("(defn f [] (or \"a\" 1))", "or is only typed where every part is a Boolean")]
    public void The_reason_for_an_unknown_type_is_the_missing_one(string source, string reason) =>
        Assert.Contains(Found(source), finding => finding.Whole?.Text?.Contains(reason, StringComparison.Ordinal) == true);
}
