using Lispish;

namespace Lispish.Tests;

/// <summary>The immutable vector: #(1 2 3) and (vector ...).</summary>
public class VectorTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("#(1 2 3)", "#(1 2 3)")]
    [InlineData("#()", "#()")]
    [InlineData("(vector 1 (+ 1 1) 3)", "#(1 2 3)")]
    [InlineData("(vector)", "#()")]
    [InlineData("#(1 #(2 3) \"a\")", "#(1 #(2 3) \"a\")")]
    [InlineData("'#(1 2)", "#(1 2)")]
    [InlineData("#(1 (+ 1 1))", "#(1 2)")] // its items are evaluated, as a map's are; quote it for the data
    [InlineData("'#(1 (+ 1 1))", "#(1 (+ 1 1))")]
    public void AVectorIsWrittenAsAHashAndItems(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(count #(1 2 3))", "3")]
    [InlineData("(first #(1 2 3))", "1")]
    [InlineData("(rest #(1 2 3))", "(2 3)")]
    [InlineData("(nth 1 #(1 2 3))", "2")]
    [InlineData("(map inc #(1 2 3))", "(2 3 4)")]
    [InlineData("(map + #(1 2) #(10 20))", "(11 22)")]
    [InlineData("(concat #(1 2 3) #(4 5 6))", "(1 2 3 4 5 6)")]
    [InlineData("(filter even? #(1 2 3 4))", "(2 4)")]
    [InlineData("(reverse #(1 2 3))", "(3 2 1)")]
    [InlineData("(apply + #(1 2 3))", "6")]
    [InlineData("(empty? #())", "true")]
    [InlineData("(empty? #(1))", "false")]
    public void AVectorIsASequence(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(= #(1 2) #(1 2))", "true")]
    [InlineData("(= #(1 2) #(1 3))", "false")]
    [InlineData("(= #(1 2) '(1 2))", "true")]
    [InlineData("(vector? #(1))", "true")]
    [InlineData("(vector? '(1))", "false")]
    [InlineData("(list? #(1))", "false")]
    public void AVectorIsComparedByItsItems(string source, string expected) => Assert.Equal(expected, Eval(source));

    // An empty collection has no items to say what T is in LINQ's Count<T>, which must not make it uncallable.
    [Theory]
    [InlineData("(count #())", "0")]
    [InlineData("(count (vector))", "0")]
    [InlineData("(count {})", "0")]
    [InlineData("(count #{})", "0")]
    public void AnEmptyCollectionCanBeCounted(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("#(1 2")]
    [InlineData("#)")]
    public void AnUnclosedVectorIsAParseError(string text) => Assert.Throws<ParseException>(() => Parser.Parse(text));
}
