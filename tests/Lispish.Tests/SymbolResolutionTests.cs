using Lispish;

namespace Lispish.Tests;

// Symbols found to be global are remembered on the node. These pin down that doing so changes nothing observable.
public class SymbolResolutionTests
{
    private static SExprBase Run(Evaluator evaluator, string source)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result;
    }

    private static string Run(string source)
    {
        using var own = new Evaluator();
        return Run(own, source).ToSyntax();
    }

    [Fact]
    public void RedefiningAGlobalIsSeenByFunctionsThatAlreadyUsedIt() =>
        Assert.Equal("(1 2)", Run("(define x 1) (define (get) x) (define first-read (get)) (define x 2) (list first-read (get))"));

    [Fact]
    public void ALocalDefinedAfterTheGlobalWasUsedShadowsIt() =>
        Assert.Equal("((1 5 5) (1 5 1))", Run("""
            (define x 1)
            (define (f define-local)
              (define before x)
              (if define-local (define x 5))
              (list before (if define-local x 5) x))
            (list (f true) (list x 5 x))
            """));

    [Fact]
    public void AParameterShadowsAGlobalOfTheSameName() =>
        Assert.Equal("(10 1)", Run("(define x 1) (define (f x) x) (list (f 10) x)"));

    [Fact]
    public void OneParsedExpressionGivesEachEvaluatorItsOwnGlobals()
    {
        var expression = Parser.Parse("x");
        using var own = new Evaluator();
        using var own2 = new Evaluator();
        var (one, two) = (own, own2);
        Run(one, "(define x 1)");
        Run(two, "(define x 2)");
        Assert.Equal("1", one.Eval(expression).ToSyntax());
        Assert.Equal("2", two.Eval(expression).ToSyntax());
        Assert.Equal("1", one.Eval(expression).ToSyntax());
    }

    [Fact]
    public void ABindingThatDoesNotExistInAnotherEvaluatorStaysUnbound()
    {
        var expression = Parser.Parse("x");
        using var own = new Evaluator();
        using var own2 = new Evaluator();
        var (one, two) = (own, own2);
        Run(one, "(define x 1)");
        one.Eval(expression);
        var error = Assert.Throws<EvalException>(() => two.Eval(expression));
        Assert.Equal("Unbound symbol: x", error.Detail);
    }

    [Fact]
    public void EvaluatingASymbolDoesNotChangeItsEqualityOrHash()
    {
        using var evaluator = new Evaluator();
        Run(evaluator, "(define x 1)");
        var used = Parser.Parse("x");
        var fresh = Parser.Parse("x");
        evaluator.Eval(used);
        Assert.Equal(fresh, used);
        Assert.Equal(fresh.GetHashCode(), used.GetHashCode());
        Assert.NotEqual(Parser.Parse("y"), used);
    }

    [Fact]
    public void SpecialFormNamesStillWorkAfterBeingEvaluatedRepeatedly() =>
        Assert.Equal("(1 2)", Run("(define (f n) (if (< n 3) (cons n (f (+ n 1))) nil)) (f 1)"));
}
