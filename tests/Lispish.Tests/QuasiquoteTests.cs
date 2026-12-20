using Lispish;

namespace Lispish.Tests;

/// <summary><c>`x</c> quotes a template, <c>,x</c> puts a value into it and <c>,@x</c> splices a sequence in.</summary>
public class QuasiquoteTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("`a", "a")]
    [InlineData("`1", "1")]
    [InlineData("`()", "()")]
    [InlineData("`(a (b c))", "(a (b c))")]
    [InlineData("(let (x 1) `(a ,x ,(+ x 1)))", "(a 1 2)")]
    [InlineData("(let (x 1) `,x)", "1")]
    [InlineData("(let (x '(1 2)) `(a ,@x b))", "(a 1 2 b)")]
    [InlineData("`(a ,@nil ,@() b)", "(a b)")]
    [InlineData("`(,@(map (lambda (n) (* n n)) '(1 2 3)))", "(1 4 9)")]
    [InlineData("(let (x 1) `'(,x))", "'(1)")]
    [InlineData("(let (x 1) `(a `(b ,x ,(c ,x))))", "(a `(b ,x ,(c 1)))")] // one unquote is the inner template's, two reach ours
    [InlineData("(let (x 1) `(a `(b ,,x)))", "(a `(b ,1))")]          // likewise
    public void FillsInTemplates(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void AHashNameIsAFreshNameSharedWithinOneTemplate()
    {
        Assert.Equal("true", Eval("(define f `(x# x#)) (= (first f) (first (rest f)))"));
        Assert.Equal("false", Eval("(= `x# `x#)"));
        Assert.Equal("false", Eval("(= `x# 'x#)"));
        Assert.StartsWith("x__", Eval("`x#"));
        Assert.StartsWith("'x__", Eval("`'x#"));
    }

    [Fact]
    public void GensymGivesAFreshName()
    {
        Assert.Equal("false", Eval("(= (gensym) (gensym))"));
        Assert.StartsWith("tmp__", Eval("(gensym \"tmp\")"));
    }

    [Theory]
    [InlineData("(symbol \"abc\")", "abc")]
    [InlineData("(= (symbol \"abc\") 'abc)", "true")]
    [InlineData("(symbol? (symbol \"a-b?\"))", "true")]
    [InlineData("(defmacro m (x) (symbol (str x \"-twice\"))) (define (b-twice) 2) (m b)", "#<function b-twice>")]
    public void SymbolMakesANameFromText(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(symbol 1)", "symbol: expected a string, got 1")]
    [InlineData("(symbol)", "symbol expects (symbol \"name\")")]
    [InlineData("(symbol \"\")", "symbol: a name cannot be empty")]
    [InlineData("(symbol \"a b\")", "symbol: a name cannot hold spaces, brackets, quotes or semicolons, got \"a b\"")]
    [InlineData("(symbol \"(x\")", "symbol: a name cannot hold spaces, brackets, quotes or semicolons, got \"(x\"")]
    [InlineData("(symbol \"it's\")", "symbol: a name cannot hold spaces, brackets, quotes or semicolons, got \"it's\"")]
    public void SymbolNeedsAName(string source, string message) =>
        Assert.Equal(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Theory]
    [InlineData(",x", "unquote (,) can only be used inside a quasiquote (`)")]
    [InlineData(",@x", "unquote-splicing (,@) can only be used inside a quasiquote (`)")]
    [InlineData("`,@(list 1)", "unquote-splicing (,@) needs a list to splice into")]
    [InlineData("`(,@1)", "unquote-splicing (,@): expected a list or sequence, got 1")]
    public void ReportsMistakes(string source, string message) =>
        Assert.Equal(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);
}
