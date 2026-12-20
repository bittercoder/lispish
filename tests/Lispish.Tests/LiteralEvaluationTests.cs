using Lispish;

namespace Lispish.Tests;

/// <summary>{...}, #{...} and #(...) evaluate what they hold, as Clojure's literals do, and quote gives the data.</summary>
public class LiteralEvaluationTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("{:a (+ 1 2)}", "{:a 3}")]
    [InlineData("#{(+ 1 1)}", "#{2}")]
    [InlineData("#(1 (+ 1 1))", "#(1 2)")]
    [InlineData("(let (x 5) {:k x})", "{:k 5}")]
    [InlineData("(let (x 5) #(x x))", "#(5 5)")]
    [InlineData("(let (x 5) (count #{x}))", "1")]
    [InlineData("(let (k :a) (get {k 1} k))", "1")]
    [InlineData("{:a #(1 (+ 1 1))}", "{:a #(1 2)}")]
    [InlineData("(get {:b {:c #{(+ 1 2)}}} :b)", "{:c #{3}}")]
    [InlineData("(let (n (atom 0)) #((swap! n inc) (swap! n inc) (swap! n inc)))", "#(1 2 3)")]
    [InlineData("(do (defmacro two () 2) {:a (two)})", "{:a 2}")]
    [InlineData("(map (lambda (x) {:n x}) '(1 2))", "({:n 1} {:n 2})")]
    [InlineData("(let (f (lambda (x) #(x x))) (f 3))", "#(3 3)")]
    public void WhatALiteralHoldsIsEvaluated(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("'{:a (+ 1 2)}", "{:a (+ 1 2)}")]
    [InlineData("'#(1 (+ 1 1))", "#(1 (+ 1 1))")]
    [InlineData("'#{(+ 1 2)}", "#{(+ 1 2)}")]
    [InlineData("'{:a #(x)}", "{:a #(x)}")]
    [InlineData("(first (list '#(a b)))", "#(a b)")]
    public void QuoteGivesTheData(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("`{:a ,(+ 1 2)}", "{:a 3}")]
    [InlineData("`#(1 ,(+ 1 1))", "#(1 2)")]
    [InlineData("`#{,(+ 1 1)}", "#{2}")]
    [InlineData("(let (xs '(1 2)) `#(,@xs 3))", "#(1 2 3)")]
    [InlineData("(let (x 7) `{:k ,x})", "{:k 7}")]
    public void AQuasiquotedLiteralHasItsUnquotesFilledIn(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void AMacroTemplateMakesALiteralThatIsEvaluatedWhereItIsUsed() =>
        Assert.Equal("{:v 5}", Eval("(defmacro boxed (e) `{:v ,e}) (boxed (+ 2 3))"));

    [Theory]
    [InlineData("(let (x 1 y 1) {x 1 y 2})")]
    [InlineData("(let (x 1 y 1) #{x y})")]
    public void ADuplicateFoundWhenALiteralIsEvaluatedIsAnError(string source) =>
        Assert.Throws<EvalException>(() => Eval(source));

    [Fact]
    public async Task AnAwaitInALiteralIsWaitedFor()
    {
        using var evaluator = new Evaluator();
        evaluator.Define("later", args => Evaluator.FromDotNet(Task.FromResult((int)((IntValue)args[0]).Value)));
        Assert.Equal("{:a 5}", (await evaluator.EvalAllAsync(
            "(define-async (f) {:a (await (later 5))}) (await (f))")).ToSyntax());
        Assert.Equal("#(6 7)", (await evaluator.EvalAllAsync(
            "(define-async (h) #((await (later 6)) 7)) (await (h))")).ToSyntax());
        Assert.Equal("#{4}", (await evaluator.EvalAllAsync("(define-async (g) #{(await (later 4))}) (await (g))")).ToSyntax());
    }
}
