using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DotNetSequenceTests
{
    private const string Setup =
        "(define l (new System.Collections.Generic.List<System.Int32> '(1 2 3))) "
        + "(define a (.Split \"a,b\" \",\")) "
        + "(define d (new System.Collections.Generic.Dictionary<System.String,System.Int32>)) (set! (.Item d \"x\") 1) "
        + "(define none (new System.Collections.Generic.List<System.Int32>)) ";

    [Theory]
    [InlineData("(first l)", "1")]
    [InlineData("(rest l)", "(2 3)")]
    [InlineData("(first a)", "\"a\"")]
    [InlineData("(map (lambda (x) (+ x 1)) l)", "(2 3 4)")]
    [InlineData("(filter (lambda (x) (> x 1)) l)", "(2 3)")]
    [InlineData("(take 1 a)", "(\"a\")")]
    [InlineData("(cons 0 l)", "(0 1 2 3)")]
    [InlineData("(apply + l)", "6")]
    [InlineData("(empty? l)", "false")]
    [InlineData("(empty? none)", "true")]
    [InlineData("(first none)", "nil")]
    [InlineData("(map (lambda (p) (.Key p)) d)", "(\"x\")")]
    [InlineData("(= (rest l) '(2 3))", "true")]
    [InlineData("(.Count (new System.Collections.Generic.List<System.Int32> l))", "3")]
    public void Reads(string source, string expected) =>
        Assert.Equal(expected, Eval(Setup + source));

    [Fact]
    public void Other_objects_are_not_sequences() => Fails(
        "first: expected a list, got #<System.Version>", "(first (new System.Version 1 0))");
}
