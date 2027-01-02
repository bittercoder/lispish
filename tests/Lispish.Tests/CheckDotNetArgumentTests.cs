using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What a strict check says of .NET calls that no method can take, and of misspelt members.</summary>
public sealed class CheckDotNetArgumentTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(defn f [] :returns Object (System.Math:Abs \"a\"))")]
    [InlineData("(defn f [(s :type String)] :returns Object (.Substring s \"x\"))")]
    [InlineData("(defn f [] :returns Object (.IndexOf \"abc\" 5.5))")]
    [InlineData("(defn f [] :returns Object (new System.Text.StringBuilder true))")]
    public void Arguments_that_no_method_takes_are_an_error(string source) =>
        Assert.Equal(1, Assert.Single(Found(source)).Severity);

    [Theory]
    [InlineData("(defn f [] :returns Object (System.Math:Max 1 2.5))")]
    [InlineData("(defn f [] :returns Object (System.String:Join \",\" (list 1 2)))")]
    [InlineData("(defn f [] :returns Object (System.String:Format \"{0}{1}\" 1 2))")]
    [InlineData("(defn f [(n :type Integer)] :returns Object (.IndexOf \"abc\" \"b\" n))")]
    [InlineData("(defn f [(s :type (or String nil))] :returns Object (System.Math:Abs s))")]
    [InlineData("(defn f [(n :type String)] :returns Object (new System.Xml.Linq.XElement n))")]
    public void Arguments_that_a_method_may_take_are_not_reported(string source) => Assert.Empty(Found(source));

    private const string Misspelt = "(defn f [(s :type String)] :returns Object (.Lenght s))";

    [Fact]
    public void A_misspelt_member_is_an_error_in_strict_mode() => Assert.Equal(1, Assert.Single(Found(Misspelt)).Severity);

    [Fact]
    public void A_misspelt_member_is_a_warning_in_loose_mode() =>
        Assert.Equal(2, Assert.Single(Found("(language :types :loose)\n" + Misspelt)).Severity);
}
