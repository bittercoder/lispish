using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class CollectionReviewTests
{
    [Theory]
    [InlineData("mutable-set: System.Void cannot be the type of an item", "(mutable-set void)")]
    [InlineData("mutable-dict: System.Void cannot be the type of an item", "(mutable-dict (void int))")]
    [InlineData("mutable-dict: System.Void cannot be the type of an item", "(mutable-dict (int void))")]
    public void RejectsATypeNothingCanHave(string message, string source) => Fails(message, source);

    [Theory]
    // A value of a class that is not public is inferred as the public class it is.
    [InlineData("(mutable-dict (1 System.Text.Encoding:UTF8))", "#<System.Collections.Generic.Dictionary<System.Int64,System.Text.UTF8Encoding>>")]
    // A variable with the name of a type is a variable.
    [InlineData("(let (guid \"k\" datetime 5) (.Item (mutable-dict (guid datetime)) \"k\"))", "5")]
    [InlineData("(define object \"k\") (.Count (mutable-set object \"b\"))", "2")]
    [InlineData("(define (f char) (mutable-set char)) (f \"a\")", "#<System.Collections.Generic.HashSet<System.String>>")]
    [InlineData("(mutable-set int)", "#<System.Collections.Generic.HashSet<System.Int32>>")]
    // nil is not a key, and other dictionaries can be read.
    [InlineData("(has? (mutable-dict (\"a\" 1)) nil)", "false")]
    [InlineData("(get (mutable-dict (\"a\" 1)) nil 0)", "0")]
    [InlineData("(has? (mutable-set \"a\" nil) nil)", "true")]
    [InlineData("(has? (mutable-dict (int int) (1 2)) 1)", "true")]
    [InlineData("(define d (new System.Collections.Specialized.OrderedDictionary)) (put! d \"a\" 1) (list (has? d \"a\") (get d \"a\") (get d \"b\" 2))", "(true 1 2)")]
    // ExpandoObject is a dictionary only through its interface.
    [InlineData("(define bag (new System.Dynamic.ExpandoObject)) (put! (as System.Collections.Generic.IDictionary<string,object> bag) \"a\" 1) (list (has? bag \"a\") (has? bag \"b\") (has? bag nil) (get bag \"a\") (get bag \"b\" 2))", "(true false false 1 2)")]
    // A program's own definition comes first.
    [InlineData("(define (mutable-dict x) x) (mutable-dict 1)", "1")]
    [InlineData("(let (mutable-set (lambda (x y) y)) (mutable-set 1 2))", "2")]
    [InlineData("(define-async (mutable-dict x) x) (define-async (f) (await (mutable-dict (await (System.Threading.Tasks.Task:FromResult<long> 3))))) (await (f))", "3")]
    public void Works(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    // A set, or a .NET list, is not a dictionary, though Contains finds things in it.
    [InlineData("get: expected a dictionary, got #{1}", "(get #{1} 1)")]
    [InlineData("get: expected a dictionary, got #{1}", "(get #{1} 2)")]
    [InlineData("get: expected a dictionary, got #<System.Collections.Generic.HashSet<System.Int64>>", "(get (mutable-set 1) 1)")]
    [InlineData("get: expected a dictionary, got #<System.Collections.Generic.HashSet<System.Int64>>", "(get (mutable-set 1) 2)")]
    [InlineData("get: expected a dictionary, got #<System.Collections.Generic.List<System.Int32>>", "(get (new System.Collections.Generic.List<int> (list 5 6)) 6)")]
    [InlineData("get: expected a dictionary, got :a", "(get :a 1)")]
    public void GetReadsOnlyDictionaries(string message, string source) => Fails(message, source);

    [Theory]
    [InlineData("(nth -1 (list 1 2))", "nil")]
    [InlineData("(nth -1 #(1 2))", "nil")]
    public void NothingIsBeforeTheFirstItem(string source, string expected) => Assert.Equal(expected, Eval(source));
}
