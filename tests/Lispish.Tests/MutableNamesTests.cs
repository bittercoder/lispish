using Lispish;

namespace Lispish.Tests;

/// <summary>mutable-dict and mutable-set make the .NET collections. There are no other names for them.</summary>
public class MutableNamesTests
{
    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(let (d (mutable-dict (\"a\" 1))) (put! d \"b\" 2) (count d))", "2")]
    [InlineData("(get (mutable-dict (\"a\" 1)) \"a\")", "1")]
    [InlineData("(.Count (mutable-dict (string int)))", "0")]
    [InlineData("(let (s (mutable-set 1 2)) (.Add s 3) (count s))", "3")]
    [InlineData("(has? (mutable-set int 1) 1)", "true")]
    [InlineData("(immutable? (mutable-dict))", "false")]
    [InlineData("(immutable? (mutable-set))", "false")]
    public void TheNamesMakeTheCollections(string source, string expected) => Assert.Equal(expected, Run(source));

    [Fact]
    public void ADuplicateKeyNamesTheFormThatWasWritten()
    {
        var error = Assert.Throws<EvalException>(() => Run("(mutable-dict (\"a\" 1) (\"a\" 2))"));
        Assert.StartsWith("mutable-dict:", error.Message);
        error = Assert.Throws<EvalException>(() => Run("(mutable-set int \"a\")"));
        Assert.StartsWith("mutable-set:", error.Message);
    }

    [Theory]
    [InlineData("(dict (\"a\" 1))")]
    [InlineData("(hash-set 1)")]
    public void TheOldNamesAreNotThere(string source) => Assert.Throws<EvalException>(() => Run(source));

    [Fact]
    public void AProgramCanUseTheOldNamesForItsOwnFunctions() =>
        Assert.Equal("5", Run("(define (dict x) x) (define (hash-set x) x) (+ (dict 2) (hash-set 3))"));

    [Fact]
    public void TheMatchPatternIsCalledDict() =>
        Assert.Equal("3", Run("(match (mutable-dict (\"a\" 3)) (dict \"a\" x) x)"));
}
