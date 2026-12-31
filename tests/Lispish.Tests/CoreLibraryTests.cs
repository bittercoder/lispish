using Lispish;

namespace Lispish.Tests;

/// <summary>Numbers, sequences, logic and pairs from the core library, and map over several sequences.</summary>
public class CoreLibraryTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(mod 7 3)", "1")]
    [InlineData("(mod -7 3)", "2")]
    [InlineData("(mod 7 -3)", "-2")]
    [InlineData("(rem 7 3)", "1")]
    [InlineData("(rem -7 3)", "-1")]
    [InlineData("(rem 7 -3)", "1")]
    [InlineData("(mod 7.5 2)", "1.5")]
    [InlineData("(rem -7.5 2)", "-1.5")]
    [InlineData("(abs -3)", "3")]
    [InlineData("(abs 2.5)", "2.5")]
    [InlineData("(abs -1/2)", "1/2")]
    [InlineData("(min 3 1 2)", "1")]
    [InlineData("(max 3 1 2)", "3")]
    [InlineData("(max 5)", "5")]
    [InlineData("(inc 1)", "2")]
    [InlineData("(dec 1)", "0")]
    [InlineData("(zero? 0)", "true")]
    [InlineData("(zero? 0.0)", "true")]
    [InlineData("(zero? 1)", "false")]
    [InlineData("(pos? 1)", "true")]
    [InlineData("(pos? 0)", "false")]
    [InlineData("(neg? -1)", "true")]
    [InlineData("(neg? 0)", "false")]
    [InlineData("(even? 4)", "true")]
    [InlineData("(even? 3)", "false")]
    [InlineData("(odd? 3)", "true")]
    [InlineData("(odd? -3)", "true")]
    [InlineData("(number? 1)", "true")]
    [InlineData("(number? 1/2)", "true")]
    [InlineData("(number? 2.5)", "true")]
    [InlineData("(number? 1.5M)", "true")]
    [InlineData("(number? \"1\")", "false")]
    [InlineData("(number? nil)", "false")]
    [InlineData("(integer? 3)", "true")]
    [InlineData("(integer? 3N)", "true")]
    [InlineData("(integer? 1/2)", "false")]
    [InlineData("(integer? 2.0)", "false")]
    public void Numbers(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void ModByZeroIsAnError() => Assert.ThrowsAny<Exception>(() => Eval("(mod 1 0)"));

    [Theory]
    [InlineData("(reduce + 0 '(1 2 3))", "6")]
    [InlineData("(reduce + 0 nil)", "0")]
    [InlineData("(reduce + '(1 2 3))", "6")]
    [InlineData("(reduce + '())", "nil")]
    [InlineData("(reduce (fn [a b] (str a b)) \"\" '(1 2 3))", "\"123\"")]
    [InlineData("(reduce - 10 '(1 2))", "7")]
    [InlineData("(reduce + 0 (range 1 101))", "5050")]
    [InlineData("(range 3)", "(0 1 2)")]
    [InlineData("(range 2 5)", "(2 3 4)")]
    [InlineData("(range 0 10 3)", "(0 3 6 9)")]
    [InlineData("(range 5 0 -2)", "(5 3 1)")]
    [InlineData("(range 3 3)", "()")]
    [InlineData("(take 3 (range))", "(0 1 2)")]
    [InlineData("(reduce + 0 (range 100000))", "4999950000")]
    [InlineData("(concat)", "()")]
    [InlineData("(concat '(1) '(2 3) nil '(4))", "(1 2 3 4)")]
    [InlineData("(append '(1) '(2))", "(1 2)")]
    [InlineData("(take 3 (concat (range 2) (range)))", "(0 1 0)")]
    [InlineData("(count '(1 2 3))", "3")]
    [InlineData("(count nil)", "0")]
    [InlineData("(count \"abc\")", "3")]
    [InlineData("(count (mutable-dict))", "0")]
    [InlineData("(flatten '(1 (2 (3 4)) () 5))", "(1 2 3 4 5)")]
    [InlineData("(flatten nil)", "()")]
    [InlineData("(flatten [1 [2 [3]] (list 4 [5])])", "(1 2 3 4 5)")]
    [InlineData("(flatten (list 1 [] #{2}))", "(1 #{2})")]
    [InlineData("(sort '(3 1 2))", "(1 2 3)")]
    [InlineData("(sort '(\"b\" \"a\"))", "(\"a\" \"b\")")]
    [InlineData("(sort > '(3 1 2))", "(3 2 1)")]
    [InlineData("(sort nil)", "()")]
    [InlineData("(map + '(1 2 3) '(10 20 30))", "(11 22 33)")]
    [InlineData("(map list '(1 2 3) '(a b))", "((1 a) (2 b))")]
    [InlineData("(map + '(1 2) '(10 20) '(100 200))", "(111 222)")]
    [InlineData("(take 2 (map + (range) (range)))", "(0 2)")]
    public void Sequences(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(not= 1 2)", "true")]
    [InlineData("(not= 1 1)", "false")]
    [InlineData("(not= 1 1 2)", "true")]
    [InlineData("(!= 1 2)", "true")]
    [InlineData("(!= 1 1)", "false")]
    [InlineData("(!= 1 1 2)", "true")]
    [InlineData("(xor true false)", "true")]
    [InlineData("(xor true true)", "false")]
    [InlineData("(xor false false)", "false")]
    [InlineData("(xor false true)", "true")]
    public void Logic(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(cadr '(1 2 3))", "2")]
    [InlineData("(cddr '(1 2 3))", "(3)")]
    [InlineData("(caddr '(1 2 3))", "3")]
    [InlineData("(cdddr '(1 2 3 4))", "(4)")]
    [InlineData("(caar '((1 2) 3))", "1")]
    [InlineData("(cdar '((1 2) 3))", "(2)")]
    [InlineData("(cadar '((1 2) 3))", "2")]
    [InlineData("(cddddr '(1 2 3 4 5))", "(5)")]
    [InlineData("(cadddr '(1 2 3 4))", "4")]
    public void CarCdrCombinations(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(pair? (pair 1 2))", "true")]
    [InlineData("(pair? '(1 2))", "false")]
    [InlineData("(pair? nil)", "false")]
    [InlineData("(pair-first (pair 1 2))", "1")]
    [InlineData("(pair-second (pair 1 2))", "2")]
    [InlineData("(let [p (pair 1 2)] (set-pair-first! p 10) (pair-first p))", "10")]
    [InlineData("(let [p (pair 1 2)] (set-pair-second! p 20) (pair-second p))", "20")]
    [InlineData("(let [p (pair 1 2)] (set-pair-second! p (pair 3 nil)) (pair-first (pair-second p)))", "3")]
    [InlineData("(pair 1 (pair \"a\" nil))", "#<pair 1 #<pair \"a\" nil>>")]
    [InlineData("(= (pair 1 2) (pair 1 2))", "false")]
    [InlineData("(let [p (pair 1 2)] (= p p))", "true")]
    [InlineData("(str (pair 1 (pair 2 nil)))", "\"#<pair 1 #<pair 2 nil>>\"")]
    public void Pairs(string source, string expected) => Assert.Equal(expected, Eval(source));
}
