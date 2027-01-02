using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What strict mode asks of match and case over a type whose values cannot be listed.</summary>
[LooseByDefault]
public sealed class StrictCoverageTests
{
    private static List<string> Found(string type, string body, string mode = "(language :types :strict)\n") =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp",
                $"{mode}(deftype Person {{:name String}})\n(defn f [(x :type {type})] :returns Any {body})")
            .Where(f => f.Severity <= 2).Select(f => f.Whole?.Text ?? f.Message)
    ];

    [Theory]
    [InlineData("Integer", "(match x 1 \"one\")", "match: not exhaustive, missing Integer")]
    [InlineData("String", "(match x \"a\" 1)", "match: not exhaustive, missing String")]
    [InlineData("String", "(match x (String s :Length 1) 1)", "match: not exhaustive, missing String")]
    [InlineData("(Vector Integer)", "(match x [a] 1)", "match: not exhaustive, missing (list) and (list _ _ & _)")]
    [InlineData("(Seq Integer)", "(match x [a & _] 1)", "match: not exhaustive, missing (list)")]
    [InlineData("Integer", "(case x 1 \"one\")", "case: not exhaustive, missing Integer")]
    [InlineData("String", "(case x \"a\" 1 (\"b\" \"c\") 2)", "case: not exhaustive, missing String")]
    [InlineData("Boolean", "(case x true 1)", "case: not exhaustive, missing false")]
    [InlineData("(one-of :a :b)", "(case x :a 1)", "case: not exhaustive, missing :b")]
    [InlineData("System.DayOfWeek", "(case x System.DayOfWeek:Monday 1)", "case: not exhaustive, missing :Sunday, :Tuesday")]
    [InlineData("Seq", "(match x [] 0 [a & _] 1)", "match: not exhaustive, missing Seq")]
    [InlineData("(one-of 2147483647 0)", "(case x 0 2)", "case: not exhaustive, missing 2147483647")]
    public void A_value_that_is_left_out_is_reported_in_strict_mode(string type, string body, string said)
    {
        Assert.StartsWith(said, Assert.Single(Found(type, body)));
        Assert.Empty(Found(type, body, ""));
    }

    [Theory]
    [InlineData("Integer", "(match x 1 \"one\" _ \"more\")")]
    [InlineData("Integer", "(match x 1 \"one\" (Integer i) \"more\")")]
    [InlineData("Integer", "(match x n n)")]
    [InlineData("Any", "(match x 1 \"one\")")]
    [InlineData("Any", "(case x 1 \"one\")")]
    [InlineData("Integer", "(case x 1 \"one\" \"more\")")]
    [InlineData("Boolean", "(case x true 1 false 2)")]
    [InlineData("(one-of :a :b)", "(case x (:a :b) 1)")]
    [InlineData("Person", "(match x (dict :name n) n)")]
    [InlineData("(Tuple Integer String)", "(match x [a b] a)")]
    [InlineData("(Seq Integer)", "(match x [] 0 [a & _] a)")]
    [InlineData("Any", "(match 3 1 :one 2 :two)")]
    [InlineData("Any", "(case 9 0 :none)")]
    [InlineData("(one-of 2147483647 0)", "(case x System.Int32:MaxValue 1 0 2)")]
    [InlineData("(Vector Integer)", "(match x (System.Collections.IEnumerable all) 1)")]
    public void What_covers_the_type_is_left_alone(string type, string body) => Assert.Empty(Found(type, body));

    [Fact]
    public void A_type_pattern_that_no_tuple_fits_leaves_the_tuple_out() =>
        Assert.Contains("match: not exhaustive, missing (Tuple Integer String)",
            Found("(Tuple Integer String)", "(match x (Integer i) i)"));

    [Theory]
    [InlineData("String", "(match x (Integer i) 1 _ 2)", "no value of String fits (Integer i)")]
    [InlineData("String", "(match x 1 1 _ 2)", "no value of String fits 1")]
    [InlineData("String", "(match x nil 1 _ 2)", "no value of String fits nil")]
    [InlineData("Integer", "(match x \"a\" 1 _ 2)", "no value of Integer fits \"a\"")]
    public void A_clause_that_no_value_fits_is_reported(string type, string body, string said)
    {
        Assert.Equal($"match: {said}", Assert.Single(Found(type, body)));
        Assert.Empty(Found(type, body, ""));
    }

    [Theory]
    [InlineData("Double", "(match x 1 1 _ 2)")]
    [InlineData("Number", "(match x 1 1 2.5 2 _ 3)")]
    [InlineData("Any", "(match x (Integer i) 1 _ 2)")]
    public void A_clause_that_may_fit_is_left_alone(string type, string body) => Assert.Empty(Found(type, body));
}
