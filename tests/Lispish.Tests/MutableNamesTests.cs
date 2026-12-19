using Lispish;

namespace Lispish.Tests;

/// <summary>mutable-dict and mutable-set make the .NET collections. dict and hash-set still do, and say they are old.</summary>
public class MutableNamesTests
{
    private readonly List<string> _warnings = [];

    private string Run(string source, Evaluator? evaluator = null)
    {
        evaluator ??= new Evaluator { DeprecationWarning = _warnings.Add };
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
    public void TheNewNamesMakeTheCollections(string source, string expected)
    {
        Assert.Equal(expected, Run(source));
        Assert.Empty(_warnings);
    }

    [Fact]
    public void ADuplicateKeyNamesTheFormThatWasWritten()
    {
        var error = Assert.Throws<EvalException>(() => Run("(mutable-dict (\"a\" 1) (\"a\" 2))"));
        Assert.StartsWith("mutable-dict:", error.Message);
        error = Assert.Throws<EvalException>(() => Run("(mutable-set int \"a\")"));
        Assert.StartsWith("mutable-set:", error.Message);
    }

    [Fact]
    public void TheOldNamesStillWorkAndAreWarnedOfOnceEach()
    {
        var evaluator = new Evaluator { DeprecationWarning = _warnings.Add };
        Assert.Equal("1", Run("(get (dict (\"a\" 1)) \"a\")", evaluator));
        Assert.Equal("2", Run("(count (dict (\"a\" 1) (\"b\" 2)))", evaluator));
        Assert.Equal("1", Run("(count (hash-set 1))", evaluator));
        Assert.Equal(2, _warnings.Count);
        Assert.Contains("dict", _warnings[0]);
        Assert.Contains("mutable-dict", _warnings[0]);
        Assert.Contains("hash-set", _warnings[1]);
        Assert.Contains("mutable-set", _warnings[1]);
    }

    [Fact]
    public void AProgramsOwnDictIsNotWarnedOf()
    {
        Assert.Equal("5", Run("(define (dict x) x) (dict 5)"));
        Assert.Empty(_warnings);
    }

    [Fact]
    public void TheMatchPatternIsStillCalledDict()
    {
        Assert.Equal("3", Run("(match (mutable-dict (\"a\" 3)) (dict \"a\" x) x)"));
        Assert.Empty(_warnings);
    }

    [Fact]
    public void TheLibrariesDoNotUseTheOldNames()
    {
        var text = new StringWriter();
        var outer = Console.Error;
        Console.SetError(text);
        try
        {
            var evaluator = new Evaluator();
            Run("(require common-lisp) (match (list 1) (list a) a)", evaluator);
        }
        finally
        {
            Console.SetError(outer);
        }

        Assert.DoesNotContain("old name", text.ToString());
    }
}
