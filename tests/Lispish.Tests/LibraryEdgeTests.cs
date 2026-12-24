namespace Lispish.Tests;

/// <summary>
/// A wrong argument to a function of the library is reported at that argument, by the function's own name, not by
/// whatever it is made of.
/// </summary>
[TestClass(DisableParallelization = true)]
public class LibraryEdgeTests
{
    // What is under the carets, and the whole rendered error.
    private static (string Underlined, string Shown, EvalException Error) Fail(string source)
    {
        using var own = new Evaluator();
        var error = Assert.ThrowsAny<EvalException>(() => own.EvalAll(source));
        var shown = DiagnosticRenderer.Render(error);
        var lines = shown.Split('\n');
        var caret = Array.FindIndex(lines, l => l.Contains('^'));
        Assert.True(caret > 0, shown);
        var from = lines[caret].IndexOf('^');
        var length = lines[caret].Skip(from).TakeWhile(c => c == '^').Count();
        return (lines[caret - 1].Substring(from, length), shown, error);
    }

    [Theory]
    [InlineData("(last 5)", "5", "last")]
    [InlineData("(reverse 5)", "5", "reverse")]
    [InlineData("(some odd? 5)", "5", "some")]
    [InlineData("(some 5 (list 1))", "5", "some")]
    [InlineData("(every? odd? 5)", "5", "every?")]
    [InlineData("(every? 5 (list 1))", "5", "every?")]
    [InlineData("(reduce + 0 5)", "5", "reduce")]
    [InlineData("(reduce + 5)", "5", "reduce")]
    [InlineData("(reduce 5 0 (list 1))", "5", "reduce")]
    [InlineData("(flatten 5)", "5", "flatten")]
    [InlineData("(join \", \" 5)", "5", "join")]
    [InlineData("(join 5)", "5", "join")]
    [InlineData("(concat 1 (list 2))", "1", "concat")]
    [InlineData("(append (list 2) 7)", "7", "concat")]
    [InlineData("(sort 5)", "5", "sort")]
    [InlineData("(sort > 5)", "5", "sort")]
    [InlineData("(sort 5 (list 1))", "5", "sort")]
    [InlineData("((comp inc 5) 1)", "5", "comp")]
    [InlineData("((comp 5) 1)", "5", "comp")]
    [InlineData("((partial 5) 1)", "5", "partial")]
    [InlineData("(complement 5)", "5", "complement")]
    [InlineData("(range \"a\")", "\"a\"", "range")]
    [InlineData("(range 1 nil)", "nil", "range")]
    [InlineData("(nth \"a\" (list 1))", "\"a\"", "nth")]
    [InlineData("(nth 0 5)", "5", "nth")]
    [InlineData("(second 5)", "5", "second")]
    [InlineData("(max \"a\" 1)", "\"a\"", "max")]
    [InlineData("(max 1 \"a\")", "\"a\"", "max")]
    [InlineData("(min 1 2 nil)", "nil", "min")]
    [InlineData("(abs \"a\")", "\"a\"", "abs")]
    [InlineData("(inc nil)", "nil", "inc")]
    [InlineData("(dec \"a\")", "\"a\"", "dec")]
    [InlineData("(pos? nil)", "nil", "pos?")]
    [InlineData("(neg? nil)", "nil", "neg?")]
    [InlineData("(doseq (x 5) x)", "5", "doseq")]
    [InlineData("(define-async (f) (doseq (x 5) (await (go x))))\n(await (f))", "5", "doseq")]
    [InlineData("(dotimes (i \"a\") i)", "\"a\"", "dotimes")]
    public void Blames_the_argument_in_the_name_that_was_written(string source, string underlined, string name)
    {
        var (at, shown, error) = Fail(source);

        Assert.True(at == underlined, shown);
        Assert.StartsWith(name + ": ", error.Message);
        Assert.DoesNotContain("expansion", shown);
    }

    [Fact]
    public void Nth_with_the_collection_first_says_which_comes_first()
    {
        var (_, shown, _) = Fail("(nth (list 1 2) 0)");

        Assert.Contains("nth takes the index first: (nth 0 items).", shown);
    }

    [Fact]
    public void A_concat_is_checked_before_any_of_it_is_read()
    {
        var (at, _, _) = Fail("(define c (concat (range) 5))");

        Assert.Equal("5", at);
    }
}
