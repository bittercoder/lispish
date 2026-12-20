using Lispish;

namespace Lispish.Tests;

public class AssignTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(let (v 10) (set! v 2) v)", "2")]
    [InlineData("(let (v 10) (set! v 2))", "2")]
    [InlineData("(define g 1) (set! g (+ g 1)) g", "2")]
    [InlineData("(define g 1) (define (bump) (set! g (+ g 1))) (bump) (bump) g", "3")]
    [InlineData("(let (n 0) (define (inc) (set! n (+ n 1))) (inc) (inc) n)", "2")]
    [InlineData("(let (a 1) (let (b 2) (set! a b)) a)", "2")]
    [InlineData("(let (x 1) (let (x 5) (set! x 6)) x)", "1")]
    public void Assigns_a_variable(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void Fails_for_an_unbound_name()
    {
        var error = Assert.Throws<EvalException>(() => Eval("(set! nothing-here 1)"));
        Assert.Contains("nothing-here", error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    [Theory]
    [InlineData("(let (i 0) (while (< i 3) (set! i (+ i 1))) i)", "3")]
    [InlineData("(let (i 0) (while false (set! i 1)) i)", "0")]
    [InlineData("(while false 1)", "nil")]
    [InlineData("(let (i 0 total 0) (while (< i 5) (set! total (+ total i)) (set! i (+ i 1))) total)", "10")]
    [InlineData("(let (i 0) (while (< i 100000) (set! i (+ i 1))) i)", "100000")]
    public void While_loops(string source, string expected) => Assert.Equal(expected, Eval(source));
}
