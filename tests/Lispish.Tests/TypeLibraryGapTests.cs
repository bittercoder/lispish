using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check works out of the things that the built-in libraries are written with.</summary>
public sealed class TypeLibraryGapTests
{
    private const string Wanted = """
        (language :types :strict)
        (defn text [(s :type String)] :returns String s)
        (defn flag [(b :type Boolean)] :returns Boolean b)
        (defn whole [(n :type Integer)] :returns Integer n)
        (defn table [(m :type (Map Any Any))] :returns Any m)
        (defn words [(n :type Integer)] :returns String (str n))

        """;

    private static List<string> Found(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Wanted + code)
            .Where(f => f.Severity <= 2).Select(f => f.Message)
    ];

    // Neither declares a type for a parameter, so only what they return says anything of them.
    [Theory]
    [InlineData("%dictionary?")]
    [InlineData("%set-or-list?")]
    public void What_a_library_function_returns_is_seen(string function) =>
        Assert.Empty(Found($"(defn f [x] :returns Boolean (flag ({function} x)))"));

    [Fact]
    public void A_wrong_use_of_what_a_library_function_returns_is_reported() =>
        Assert.Contains("is a Boolean", Assert.Single(Found("(defn f [x] :returns String (text (%dictionary? x)))")));

    [Theory]
    [InlineData("(defn f [(x :type Any)] :returns Any (if (hash-map? x) (table x) nil))")]
    [InlineData("(defn f [x] :returns Any (when (hash-map? x) (table x)))")]
    public void A_test_for_a_map_narrows_what_is_unknown(string code) => Assert.Empty(Found(code));

    [Theory]
    [InlineData("(defn f [(a :type Atom)] (text (swap! a words)))")]
    [InlineData("(defn f [(a :type Atom)] (text (swap! a (fn [x] \"s\"))))")]
    [InlineData("(defn f [(a :type Atom)] (table (swap! a assoc :k (hash-map))))")]
    [InlineData("(defn f [] (let [a (atom 1)] (text (swap! a words))))")]
    public void Swap_gives_what_its_function_does(string code) =>
        Assert.DoesNotContain(Found(code), m => m.Contains("unknown until it runs"));

    [Fact]
    public void A_wrong_use_of_what_swap_gives_is_reported() =>
        Assert.Contains("is a String", Assert.Single(Found("(defn f [(a :type Atom)] :returns Integer (whole (swap! a words)))")));

    [Fact]
    public void Swap_of_a_function_that_cannot_be_followed_is_unknown() =>
        Assert.Contains(Found("(defn f [(a :type Atom)] :returns String (text (swap! a (partial + 1))))"),
            m => m.Contains("unknown until it runs"));

    [Fact]
    public void Assoc_of_nil_is_a_map() => Assert.Empty(Found("(defn f [] :returns Any (table (assoc nil :k 1)))"));

    [Theory]
    [InlineData("(defn f [(xs :type (Seq String))] :returns Any (table (reduce (fn [acc x] (assoc acc x 1)) {} xs)))")]
    [InlineData("(defn f [(xs :type (Seq String))] (whole (reduce (fn [acc x] (+ acc 1)) 0 xs)))")]
    public void The_start_of_reduce_types_what_it_has_so_far(string code) => Assert.Empty(Found(code));

    [Fact]
    public void What_reduce_has_so_far_is_unknown_where_a_turn_cannot_be_typed() =>
        Assert.Contains(Found("(defn f [(xs :type Seq)] :returns Any (reduce (fn [acc x] (whole acc) x) 0 xs))"),
            m => m.Contains("unknown until it runs"));
}
