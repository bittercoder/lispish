using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DictTests
{
    private const string StringLong = "#<System.Collections.Generic.Dictionary<System.String,System.Int64>>";
    private const string StringInt = "#<System.Collections.Generic.Dictionary<System.String,System.Int32>>";

    [Theory]
    [InlineData("(mutable-dict (string long) (\"Ada\" 36))", StringLong)]
    [InlineData("(mutable-dict (string int) (\"Ada\" 36))", StringInt)]
    [InlineData("(mutable-dict (string long))", StringLong)]
    [InlineData("(mutable-dict (\"Ada\" 36) (\"Alan\" 41))", StringLong)]
    [InlineData("(mutable-dict)", "#<System.Collections.Generic.Dictionary<System.Object,System.Object>>")]
    [InlineData("(mutable-dict (\"a\" 1) (\"b\" \"two\"))", "#<System.Collections.Generic.Dictionary<System.String,System.Object>>")]
    [InlineData("(mutable-dict (\"a\" nil) (\"b\" \"two\"))", "#<System.Collections.Generic.Dictionary<System.String,System.String>>")]
    [InlineData("(mutable-dict (\"a\" nil) (\"b\" 2))", "#<System.Collections.Generic.Dictionary<System.String,System.Object>>")]
    [InlineData("(define k \"a\") (define v 1) (mutable-dict (k v))", StringLong)]
    [InlineData("(.Item (mutable-dict (string int) (\"Ada\" (+ 30 6))) \"Ada\")", "36")]
    [InlineData("(.Item (mutable-dict (:a 1)) :a)", "1")]
    [InlineData("(.Count (mutable-dict (string long) (\"a\" 1) (\"b\" 2)))", "2")]
    public void Makes(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("mutable-dict entries are (key value), got 1", "(mutable-dict (string long) 1)")]
    [InlineData("mutable-dict entries are (key value), got (\"a\")", "(mutable-dict (\"a\"))")]
    [InlineData("mutable-dict: \"x\" is not a System.Int64", "(mutable-dict (string long) (\"a\" \"x\"))")]
    [InlineData("mutable-dict: the key \"a\" is given twice", "(mutable-dict (\"a\" 1) (\"a\" 2))")]
    [InlineData("mutable-dict: a key cannot be nil", "(mutable-dict (nil 1))")]
    public void Rejects(string message, string source) => Fails(message, source);
}

public class HashSetTests
{
    [Theory]
    [InlineData("(mutable-set string \"a\")", "#<System.Collections.Generic.HashSet<System.String>>")]
    [InlineData("(mutable-set int)", "#<System.Collections.Generic.HashSet<System.Int32>>")]
    [InlineData("(mutable-set \"a\" \"b\")", "#<System.Collections.Generic.HashSet<System.String>>")]
    [InlineData("(mutable-set 1 \"b\")", "#<System.Collections.Generic.HashSet<System.Object>>")]
    [InlineData("(mutable-set)", "#<System.Collections.Generic.HashSet<System.Object>>")]
    [InlineData("(.Count (mutable-set \"a\" \"b\" \"a\"))", "2")]
    [InlineData("(define x 1) (.Count (mutable-set x 2))", "2")]
    public void Makes(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void RejectsAnItemOfTheWrongType() => Fails("mutable-set: 1 is not a System.String", "(mutable-set string 1)");
}

public class CollectionAccessTests
{
    private const string Ages = "(define ages (mutable-dict (\"Ada\" 36))) ";

    [Theory]
    [InlineData("(get (list 1 2) 0)", "get")]
    [InlineData("(get #(1 2) 0)", "get")]
    [InlineData("(get \"ab\" 0)", "get")]
    [InlineData("(get (map inc (list 1)) 0)", "get")]
    [InlineData("(has? (list 1 2) 0)", "has?")]
    [InlineData("(has? #(1 2) 0)", "has?")]
    public void ASequenceIsNotADictionary(string source, string name)
    {
        using var evaluator = new Evaluator();
        var thrown = Assert.ThrowsAny<EvalException>(() =>
        {
            foreach (var expression in Parser.ParseAll(source)) evaluator.Eval(expression);
        });
        Assert.Contains($"The {name} function expects", DiagnosticRenderer.Render(thrown));
    }

    [Theory]
    [InlineData("(get ages \"Ada\")", "36")]
    [InlineData("(get ages \"Grace\")", "nil")]
    [InlineData("(get ages \"Grace\" 0)", "0")]
    [InlineData("(get nil \"Grace\" 0)", "0")]
    [InlineData("(has? ages \"Ada\")", "true")]
    [InlineData("(has? ages \"Grace\")", "false")]
    [InlineData("(has? (mutable-set 1 2) 2)", "true")]
    [InlineData("(has? nil 2)", "false")]
    [InlineData("(put! ages \"Grace\" 45) (get ages \"Grace\")", "45")]
    [InlineData("(put! ages \"Ada\" 37) (get ages \"Ada\")", "37")]
    public void Works(string source, string expected) => Assert.Equal(expected, Eval(Ages + source));
}

public class AsyncCollectionFormTests
{
    [Theory]
    [InlineData("(mutable-dict (string long) (\"a\" (await (System.Threading.Tasks.Task:FromResult<long> 1))))", "a")]
    [InlineData("(mutable-set (await (System.Threading.Tasks.Task:FromResult<string> \"a\")))", "a")]
    public void CanAwait(string form, string key) => Assert.Equal(
        "true", Eval($"(define-async (f) (has? {form} \"{key}\")) (await (f))"));
}
