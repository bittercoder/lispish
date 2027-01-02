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
}
