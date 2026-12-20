using Lispish;

namespace Lispish.Tests;

/// <summary><c>(let (name value...) body...)</c> binds names one after another, as Clojure's let does.</summary>
public class LetTests
{
    private static string Eval(string source, int maxDepth = 10_000)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(let (x 1 y 2) (+ x y))", "3")]
    [InlineData("(let (x 1 y (+ x 1)) y)", "2")] // a value sees the names before it
    [InlineData("(let () 5)", "5")]
    [InlineData("(let (x 1))", "nil")]
    [InlineData("(let (x 1) x (+ x 1))", "2")] // the last body expression is the result
    [InlineData("(define x 1) (let (x 2) x)", "2")]
    [InlineData("(define x 1) (let (x 2) x) x", "1")]
    [InlineData("(define x 1) (let (x (+ x 1)) x)", "2")] // the value is read before the name is bound
    [InlineData("(let (x 1) (define y 2) y) (define y 9) y", "9")]
    // a function keeps the binding it saw, even when the name is bound again
    [InlineData("(let (x 1 f (lambda () x) x 2) (list (f) x))", "(1 2)")]
    [InlineData("(define x 0) (let (f (lambda () x) x 2) (f))", "0")]
    // but it can call itself
    [InlineData("(let (f (lambda (n) (if (= n 0) 'done (f (- n 1))))) (f 10))", "done")]
    [InlineData("(let (f (lambda () 1)) f)", "#<function f>")]
    public void BindsNamesInOrder(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void TheLastBodyExpressionIsInTailPosition() => Assert.Equal(
        "done", Eval("(define (f n) (let (m (- n 1)) (if (< m 0) 'done (f m)))) (f 10000)", maxDepth: 1));

    [Theory]
    [InlineData("(let)", "let expects (let (name value...) body...)")]
    [InlineData("(let x 1)", "let expects (let (name value...) body...)")]
    [InlineData("(let (x) x)", "let: x has no value")]
    [InlineData("(let (1 2) 3)", "let: expected a name to bind, got 1")]
    public void ReportsMistakes(string source, string message) =>
        Assert.Equal(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Fact]
    public void IsListedAmongTheSpecialForms() => Assert.Contains("let", Evaluator.SpecialForms);
}

public class ReplControlFormTests
{
    private static string Run(params string[] lines)
    {
        var output = new StringWriter();
        Repl.Run(new StringReader(string.Join('\n', lines)), output);
        return output.ToString();
    }

    [Fact]
    public void FormsCanBeTypedOverSeveralLines()
    {
        var output = Run("(define (f & xs)", "  (let (a (first xs))", "    (cond (and a (or false a)) a", "          :else 'none)))",
            "(f 7 8)", "(f)");
        Assert.Contains("> 7", output);
        Assert.Contains("> none", output);
    }

    [Theory]
    [InlineData("(an", "and")]
    [InlineData("(con", "cond")]
    [InlineData("(le", "let")]
    public void TheNewFormsAreCompleted(string typed, string name)
    {
        using var own = new Evaluator();
        Assert.Contains(name, new Completer(own).Complete(typed, typed.Length).Items);
    }
}
