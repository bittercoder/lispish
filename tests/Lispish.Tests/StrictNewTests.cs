using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode knows of what new makes.</summary>
public sealed class StrictNewTests
{
    private const string Given = "(import (System.Collections.Generic List Dictionary))\n(import System.Text.StringBuilder)\n"
        + "(defrecord Person [name])\n(defn text [(s :type String)] :returns String s)\n"
        + "(defn number [(n :type Integer)] :returns Integer n)\n(defn stream [(s :type System.IO.Stream)] :returns Any s)\n";

    private static List<string> Errors(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", "(language :types :strict)\n" + Given + code)
            .Where(f => f.Severity == 1).Select(f => f.Whole?.Text ?? f.Message)
    ];

    [Theory]
    [InlineData("(text (new System.Text.StringBuilder))", "System.Text.StringBuilder")]
    [InlineData("(text (new StringBuilder))", "System.Text.StringBuilder")]
    [InlineData("(def b (new StringBuilder))\n(text b)", "System.Text.StringBuilder")]
    [InlineData("(text (new System.Collections.Generic.List<System.String>))", "System.Collections.Generic.List<System.String>")]
    [InlineData("(text (new List<int>))", "System.Collections.Generic.List<System.Int32>")]
    [InlineData("(text (new Dictionary<String,int>))", "System.Collections.Generic.Dictionary<System.String,System.Int32>")]
    [InlineData("(text (new Person \"Ada\"))", "Person")]
    [InlineData("(number (new System.Text.StringBuilder))", "System.Text.StringBuilder")]
    public void A_value_of_the_wrong_class_is_reported(string code, string type) =>
        Assert.Contains($"which is a {type}", Assert.Single(Errors(code)));

    [Theory]
    [InlineData("(stream (new System.IO.MemoryStream))")]
    [InlineData("(number (new System.Int32))")]
    [InlineData("(number (new System.UInt32))")]
    [InlineData("(text (new String (.ToCharArray \"ab\")))")]
    [InlineData("(defn f [] :returns (Seq String) (new List<String>))")]
    [InlineData("(defn f [] :returns Integer (count (new List<int>)))")]
    [InlineData("(def b (new StringBuilder))\n(set! b \"a\")\n(text b)")]
    public void A_value_that_fits_is_not_reported(string code) => Assert.Empty(Errors(code));

    [Fact]
    public void A_member_that_the_class_lacks_is_known() =>
        Assert.Contains(
            Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", "(def b (new System.Text.StringBuilder))\n(.Nope b)"),
            f => f.Code == "unknown-member");

    [Theory]
    [InlineData("(text (new Nowhere))")]
    [InlineData("(text (new System.Nowhere))")]
    // The checker has no .NET class for a record of the file's, so nor for a list of them.
    [InlineData("(text (new List<Person>))")]
    public void Nothing_is_claimed_of_a_class_that_cannot_be_found(string code) =>
        Assert.DoesNotContain("which is a", string.Join("\n", Errors(code)));
}
