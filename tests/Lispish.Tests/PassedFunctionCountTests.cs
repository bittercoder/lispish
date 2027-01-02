using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>check reports a function passed to a call that calls it with another number of arguments.</summary>
public sealed class PassedFunctionCountTests
{
    private const string Functions = """
        (defn add [(a :type Integer) (b :type Integer)] :returns Integer (+ a b))
        (defn one [(a :type Integer)] :returns Integer a)
        (defn label [(a :type Integer) &optional note] :returns Integer a)
        (defn many [(a :type Integer) & more] :returns Integer a)

        """;

    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator())
            // An untyped function's result is strict mode's to report, which is not asked about here.
            .CheckText("file:///check.lsp", Functions + source).Where(f => f.Severity <= 1 && f.Code != "strict")
    ];

    [Theory]
    [InlineData("(count (map add [1]))", "Give map a function that takes 1 argument, or change the parameters of add.")]
    [InlineData("(count (map one [1] [2]))", "Give map a function that takes 2 arguments, or change the parameters of one.")]
    [InlineData("(count (filter add [1]))", "Give filter a function that takes 1 argument, or change the parameters of add.")]
    [InlineData("(reduce one [1 2])", "Give reduce a function that takes 2 arguments, or change the parameters of one.")]
    [InlineData("(sort-by add [1 2])", "Give sort-by a function that takes 1 argument, or change the parameters of add.")]
    [InlineData("(defn pair [a b] a)\n(count (map pair [1]))", "Give map a function that takes 1 argument, or change the parameters of pair.")]
    [InlineData("(defn pair [a b] a)\n(sort-by pair [1 2])", "Give sort-by a function that takes 1 argument, or change the parameters of pair.")]
    [InlineData("(count (map (fn [x y] x) [1]))", "Give map a function that takes 1 argument, or change its parameters.")]
    [InlineData("(sort-by (fn [x y] x) [1 2])", "Give sort-by a function that takes 1 argument, or change its parameters.")]
    public void A_function_of_another_number_of_arguments_is_reported(string source, string hint) =>
        Assert.Equal(hint, Assert.Single(Found(source)).Hint);

    [Theory]
    [InlineData("(count (map one [1]))")]
    [InlineData("(count (map add [1] [2]))")]
    [InlineData("(count (map label [1]))")]
    [InlineData("(count (map many [1] [2] [3]))")]
    [InlineData("(reduce add [1 2])")]
    [InlineData("(reduce one [1])")]
    [InlineData("(reduce one [])")]
    [InlineData("(reduce (fn [a] a) [5])")]
    [InlineData("(reduce (fn [a] a) (list 5))")]
    [InlineData("(defn single [a] a)\n(count (map single [1]))")]
    [InlineData("(defn pair [a b] a)\n(defn one-of [a] a)\n(set! pair one-of)\n(count (map pair [1]))")]
    [InlineData("(count (map (fn [x &optional y] x) [1]))")]
    public void A_function_that_takes_what_it_is_given_is_not(string source) => Assert.Empty(Found(source));

    // Reported once, against the fn type that the parameter declares.
    [Theory]
    [InlineData("(run add)")]
    [InlineData("(run (fn [a b] a))")]
    public void A_function_for_a_fn_parameter_is_reported_once(string source) =>
        Assert.Single(Found("(defn run [(k :type (fn [Integer] Any))] :returns Any (k 1))\n" + source));
}
