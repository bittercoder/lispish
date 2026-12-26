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
        error: Wrong part
          ┌─ input:1:6
          │
        1 │ (def (add a b) (+ a b))
          │      ^^^^^^^^^ def names a value, and this is not a name

        defn defines a function. Did you mean:

            (defn add [a b] (+ a b))
        """.ReplaceLineEndings("\n"),
        Rendered("(def (add a b) (+ a b))"));

    [Theory]
    [InlineData("(defn add [a b] (+ a b)) (add 1 2)", "3")]
    [InlineData("(defn add (a b) (+ a b)) (add 1 2)", "3")]
    [InlineData("(defn add \"Adds.\" [a b] (+ a b)) (add 1 2)", "3")]
    [InlineData("(defn f [a &key (b 2)] (+ a b)) (f 1 :b 3)", "4")]
    [InlineData("(defn f [] \"just this\") (f)", "\"just this\"")]
    [InlineData("(defn count-down [n] (if (> n 0) (count-down (dec n)) n)) (count-down 100000)", "0")]
    [InlineData("(define (f) (defn g [] 1) (g)) (f)", "1")]
    [InlineData("(defn-async f [a] a) (.Result (f 5))", "5")]
    [InlineData("(defn-async f \"doc\" [a] (await (System.Threading.Tasks.Task:FromResult a))) (.Result (f 5))", "5")]
    public void DefnDefinesAFunction(string code, string result) => Assert.Equal(result, Eval(code));

    [Theory]
    [InlineData("(defn f \"Adds.\" [a] a)")]
    [InlineData("(defn f [a] \"Adds.\" a)")]
    [InlineData("(defn-async f \"Adds.\" [a] a)")]
    [InlineData("(define f (fn [a] \"Adds.\" a))")]
    public void TheDocstringIsKept(string code)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(code);

        Assert.Equal("Adds.", evaluator.DocOf("f"));
    }

    [Theory]
    [InlineData("(defn (f a) a)", "defn expects (defn name [parameter...] body...)")]
    [InlineData("(defn f a)", "defn expects (defn name [parameter...] body...)")]
    [InlineData("(defn f [a])", "defn expects (defn name [parameter...] body...)")]
    public void AMisshapenDefnSaysHowItIsWritten(string code, string message)
    {
        using var evaluator = new Evaluator();

        Assert.Equal(message, Assert.Throws<EvalException>(() => evaluator.EvalAll(code)).Detail);
    }

    [Theory]
    [InlineData("(require lispish.frames :as f)\n(def fn 1)\n(f/column (f/with (f/rows [:a] [[1]]) :b (str (+ :a fn))) :b)")]
    [InlineData("(def fn 1)\n(.ToString (reify (:extends System.Object (ToString [this] (str fn)))))")]
    public void CodeTheEvaluatorWritesDoesNotCallAFnOfTheProgram(string source)
    {
        using var evaluator = new Evaluator();

        evaluator.EvalAll(source);
    }
}
