using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>The test that the libraries make of a collection says its type to strict mode.</summary>
public sealed class SeqableNarrowingTests
{
    private const string Needs = "(language :types :strict)\n(defn text [(x :type String)] :returns String x)\n";

    private static List<Finding> Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Needs + source).Where(f => f.Severity == 1)];

    [Theory]
    [InlineData("(defn f [x] :returns Any (check-arg x (%seqable? x) \"a collection\") (first (rest x)))")]
    [InlineData("(defn f [x] :returns Any (if (%seqable? x) (first x) nil))")]
    [InlineData("(defn f [(x :type (or String (List Integer)))] :returns String (if (%seqable? x) \"a\" (text x)))")]
    public void A_collection_that_was_tested_is_a_sequence(string source) => Assert.Empty(Errors(source));

    [Fact]
    public void The_lists_library_is_strict_clean()
    {
        using var source = typeof(Evaluator).Assembly.GetManifestResourceStream("Lispish.core.lists.lsp")!;
        Assert.Empty(Errors(new StreamReader(source).ReadToEnd().Replace("(needs assume)", "")));
    }

    [Fact]
    public void A_result_may_be_said_to_be_of_any_type() => Assert.Empty(Errors("(defn f [x] :returns Any x)"));

    // A library function that declares any result still gives its callers what the type table says.
    [Fact]
    public void Second_keeps_the_type_of_the_item() => Assert.Equal("wrong-type", Assert.Single(Errors(
        "(defn f [(xs :type (List Integer))] :returns String (text (second xs)))")).Code);

    [Fact]
    public void What_was_tested_is_checked() => Assert.Equal("wrong-type", Assert.Single(Errors(
        "(defn f [x] :returns String (check-arg x (%seqable? x) \"a collection\") (text x))")).Code);
}
