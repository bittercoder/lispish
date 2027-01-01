namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class OtherChoiceTests
{
    private const string Takes = "(defn take-text [(s :type String)] :returns String s)\n";

    private static IReadOnlyList<Finding> Found(string text, bool strict = true) =>
        new Checker(() => new Evaluator(), strict: strict).CheckText(Takes + text);

    [Theory]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String (take-text x))")]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String x)")]
    [InlineData("(defn f [(x :type (or Integer String))] :returns Number (+ x 1))")]
    [InlineData("(defn f [(x :type (or String Integer nil))] :returns String x)")]
    public void Strict_mode_reports_another_member_of_a_declared_or(string text) =>
        Assert.Equal("other-case", Assert.Single(Found(text)).Code);

    [Theory]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String (take-text x))")]
    public void Without_strict_mode_nothing_is_said_of_it(string text) => Assert.Empty(Found(text, strict: false));

    [Theory]
    [InlineData("(defn f [(x :type (or String Integer))] :returns String (if (matches? String x) (take-text x) \"\"))")]
    [InlineData("(defn f [(a :type Number) (b :type Number)] :returns Number (+ (max a b) 1))")]
    public void What_has_been_tested_and_what_the_library_gives_are_not_reported(string text) => Assert.Empty(Found(text));
}
