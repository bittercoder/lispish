using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode works out of results that nothing declares.</summary>
public sealed class InferredResultTests
{
    private const string Declarations =
        """
        (language :types :strict)
        (defn need [(s :type String)] :returns String s)

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            .CheckText("file:///check.lsp", Declarations + source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [(n :type Integer)] (case n 0 0 1))")]
    [InlineData("(defn f [(n :type Integer)] (case n 0 \"a\"))")]
    [InlineData("(defn f [(n :type Integer)] :returns String (need (case n 0 \"a\" (1 2) \"b\" \"c\")))")]
    [InlineData("(defn f [(n :type Integer)] :returns String (need (case n 0 \"a\")))")]
    public void A_case_has_a_known_result(string source) => Assert.Empty(Found(source));

    [Theory]
    [InlineData("(defn f [(n :type Integer)] :returns String (need (case n 0 0 1)))")]
    [InlineData("(defn f [(n :type Integer)] :returns String (need (case n 0 0 (raise-error \"no\"))))")]
    public void A_case_of_a_wrong_value_is_reported(string source) =>
        Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);

    private const string Items = "(defn f [(v :type (Vector (or String Integer)))] :returns String ";

    [Theory]
    [InlineData("(need (first v)))")]
    [InlineData("(need (second v)))")]
    [InlineData("(need (last v)))")]
    [InlineData("(let [x (first v)] (need x)))")]
    [InlineData("(need (first (reverse v))))")]
    public void An_item_of_a_declared_union_may_be_another_type(string body) =>
        Assert.Equal("other-case", Assert.Single(Found(Items + body)).Code);

    [Theory]
    [InlineData("(let [x (first v)] (if (string? x) (need x) \"\")))")]
    [InlineData("(need (first [\"a\" 1])))")]
    [InlineData("(need (first [\"a\"])))")]
    public void An_item_that_is_tested_or_undeclared_is_not_asked_about(string body) =>
        Assert.DoesNotContain(Found(Items + body), f => f.Code == "other-case");

    private const string Functions =
        """
        (defn-async later [(n :type Integer)] (+ n 1))
        (defn same<T> [(x :type T)] x)
        (defn both<T> [(x :type T)] [x x])
        (defn ev? [(n :type Integer)] (if (= n 0) true (od? (- n 1))))
        (defn od? [(n :type Integer)] (if (= n 0) false (ev? (- n 1))))

        """;

    [Fact]
    public void These_results_need_no_returns() => Assert.Empty(Found(Functions));

    [Theory]
    [InlineData("(defn-async f [] :returns String (need (await (later 1))))")]
    [InlineData("(defn-async f [] :returns String (let [t (later 1)] (need (await t))))")]
    [InlineData("(defn f [] :returns String (need (same 1)))")]
    [InlineData("(defn f [] :returns String (need (first (both 1))))")]
    [InlineData("(defn f [] :returns String (need (first (map same [1]))))")]
    [InlineData("(defn f [] :returns String (need (ev? 1)))")]
    [InlineData("(defn f [] :returns String (need (od? 1)))")]
    public void A_worked_out_result_of_the_wrong_type_is_reported(string source) =>
        Assert.Equal("wrong-type", Assert.Single(Found(Functions + source)).Code);

    [Theory]
    [InlineData("(defn f [] :returns String (need (same \"a\")))")]
    [InlineData("(defn-async g [(s :type String)] s)\n(defn-async f [] :returns String (need (await (g \"a\"))))")]
    public void A_worked_out_result_that_fits_is_not_reported(string source) =>
        Assert.Empty(Found(Functions + source));

    // Awaiting a function that ends in a task gives the task, and a result built from its own is not solved.
    [Theory]
    [InlineData("(defn-async f [(n :type Integer)] (if (= n 0) 0 (f (- n 1))))\n(defn-async g [] :returns String (need (await (f 1))))")]
    [InlineData("(defn f [(n :type Integer)] (if (= n 0) 0 (let [x (f (- n 1))] x)))\n(defn g [] :returns String (need (f 1)))")]
    public void A_result_that_cannot_be_worked_out_is_unknown(string source) =>
        Assert.Contains(Found(source), f => f.Message.Contains("unknown", StringComparison.Ordinal));

    // The two only end in calls of each other, so each gives what either of them ends in otherwise.
    [Fact]
    public void Each_of_a_cycle_gives_what_any_of_them_can()
    {
        const string cycle = "(defn a [(n :type Integer)] (if (= n 0) \"x\" (b (- n 1))))\n"
                             + "(defn b [(n :type Integer)] (if (= n 0) 0 (a (- n 1))))\n";
        Assert.Empty(Found(cycle));
        Assert.Equal("wrong-type", Assert.Single(Found(cycle + "(defn f [] :returns Boolean (a 1))")).Code);
    }

    [Fact]
    public void A_cycle_solved_within_another_leaves_its_calls_marked()
    {
        const string source = "(defn g [] :returns String (need (a 1)))\n"
                              + "(defn a [(n :type Integer)] (if (= n 0) (c n) (a (- n 1))))\n"
                              + "(defn c [(n :type Integer)] (if (= n 0) 0 (c (- n 1))))";
        Assert.Equal("wrong-type", Assert.Single(Found(source)).Code);
    }

    [Fact]
    public void An_async_function_given_to_map_has_its_parameters_judged() =>
        Assert.Equal("wrong-type",
            Assert.Single(Found("(defn-async later [(n :type Integer)] (+ n 1))\n(defn f [] (map later [\"a\"]))")).Code);

    [Theory]
    [InlineData("(need (first (filter string? v))))")]
    [InlineData("(need (first (remove integer? v))))")]
    public void An_item_that_a_predicate_chose_is_not_asked_about(string body) =>
        Assert.DoesNotContain(Found(Items + body), f => f.Code == "other-case");
}
