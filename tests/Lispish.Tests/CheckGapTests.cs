using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What a strict check says of bounded numbers and of code that never runs.</summary>
public sealed class CheckGapTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Severity <= 2)
    ];

    private const string Cups = "(cups :type (Integer :min 1))";

    [Theory]
    [InlineData($"(defn f [{Cups}] :returns Integer (* cups 3))")]
    [InlineData($"(defn f [{Cups}] :returns Integer (- cups 1))")]
    [InlineData($"(defn f [{Cups}] :returns Integer (+ cups (inc cups)))")]
    [InlineData($"(defn f [{Cups}] :returns Integer (apply + [cups cups]))")]
    public void Arithmetic_on_a_bounded_integer_gives_an_integer(string source) => Assert.Empty(Found(source));

    [Fact]
    public void A_bounded_integer_used_as_a_string_is_still_reported() =>
        Assert.Single(Found($"(defn f [{Cups}] :returns String (* cups 3))"));

    [Theory]
    [InlineData("(defn f [] :returns Integer (def y nil) (unless (nil? y) (+ y 1)) 1)")]
    [InlineData("(defn f [(x :type Integer?)] :returns Integer (if (nil? x) (if (some? x) (+ x 1) 2) x))")]
    [InlineData("(defn f [x] :returns Integer (if (nil? x) (if (some? x) (+ x 1) 2) 3))")]
    public void A_use_that_never_runs_is_not_reported(string source) => Assert.Empty(Found(source));

    [Fact]
    public void A_use_of_nil_that_does_run_is_still_reported() =>
        Assert.Single(Found("(defn f [(x :type Integer?)] :returns Integer (if (nil? x) (+ x 1) x))"));
}
