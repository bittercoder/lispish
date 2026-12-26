namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class NewDefinitionFormTests
{
    private static string Eval(string text)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(text).ToSyntax();
    }

    private static string Rendered(string text)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(text));
        return DiagnosticRenderer.Render(error);
    }

    [Theory]
    [InlineData("(def x 2) x", "2")]
    [InlineData("(def x 2)", "x")]
    [InlineData("(define (f) (def y 3) y) (f)", "3")]
    [InlineData("(def f (fn [a] a)) (f 1)", "1")]
    public void DefBindsAName(string code, string result) => Assert.Equal(result, Eval(code));

    [Theory]
    [InlineData("((fn [a b] (+ a b)) 1 2)", "3")]
    [InlineData("((fn (a b) (+ a b)) 1 2)", "3")]
    [InlineData("((fn [] 1))", "1")]
    [InlineData("((fn [a & more] more) 1 2 3)", "(2 3)")]
    [InlineData("((fn [a &optional (b 2)] (+ a b)) 1)", "3")]
    [InlineData("((fn [a &key (b 2)] (+ a b)) 1 :b 5)", "6")]
    [InlineData("(.Result ((fn-async [a] a) 4))", "4")]
    public void FnMakesAFunction(string code, string result) => Assert.Equal(result, Eval(code));

    [Theory]
    [InlineData("(define (f fn) (fn 1)) (f inc)", "2")]
    [InlineData("(let (def inc) (def 1))", "2")]
    [InlineData("(define (defn x) x) (defn 1)", "1")]
    public void TheNewNamesCanStillBeUsedForSomethingElse(string code, string result) => Assert.Equal(result, Eval(code));

    [Fact]
    public void DefOfASignatureSaysToUseDefn() => Assert.Equal(
        """
        error: def expects (def name value)
          ┌─ input:1:6
          │
        1 │ (def (add a b) (+ a b))
          │      ^^^^^^^^^ def names a value, and this is not a name

        defn defines a function. Did you mean:

            (defn add [a b] (+ a b))
        """.ReplaceLineEndings("\n"),
        Rendered("(def (add a b) (+ a b))"));
}
