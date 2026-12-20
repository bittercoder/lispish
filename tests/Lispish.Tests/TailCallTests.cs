using Lispish;

namespace Lispish.Tests;

/// <summary>
/// A call in tail position (an if branch, or the last body expression of a function) doesn't nest. The depth limits
/// here are tiny, so a test only passes if its calls really are made without nesting.
/// </summary>
public class TailCallTests
{
    private const string CountDown = "(define (count-down n) (if (= n 0) 'done (count-down (- n 1))))";

    private static string Eval(int maxDepth, string source)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Fact]
    public void SelfTailCall_RunsFarBeyondTheDepthLimit() =>
        Assert.Equal("done", Eval(1, CountDown + "(count-down 1000000)"));

    [Theory]
    // in the "then" branch
    [InlineData("(define (f n) (if (> n 0) (f (- n 1)) n)) (f 10000)", "0")]
    // accumulating a result
    [InlineData("(define (sum n total) (if (= n 0) total (sum (- n 1) (+ total n)))) (sum 100000 0)", "5000050000")]
    // the last of several body expressions
    [InlineData("(define (f n) (define m (- n 1)) (if (< m 0) 'done (f m))) (f 10000)", "done")]
    [InlineData("(define (f n) 'ignored (if (= n 0) 'done (f (- n 1)))) (f 10000)", "done")]
    // nested ifs
    [InlineData("(define (f n) (if (> n 0) (if true (f (- n 1)) 'no) 'done)) (f 10000)", "done")]
    // mutual recursion
    [InlineData("(define (ev? n) (if (= n 0) true (od? (- n 1)))) (define (od? n) (if (= n 0) false (ev? (- n 1)))) (ev? 100001)", "false")]
    // calling a function received as an argument
    [InlineData("(define (f self n) (if (= n 0) 'done (self self (- n 1)))) (f f 10000)", "done")]
    // an immediately applied lambda in tail position
    [InlineData("(define (f n) (if (= n 0) 'done ((lambda (m) (f m)) (- n 1)))) (f 10000)", "done")]
    public void TailCalls_DoNotNest(string source, string expected) => Assert.Equal(expected, Eval(1, source));

    [Theory]
    [InlineData("(define (f n) (+ 1 (f n))) (f 1)")]               // an argument
    [InlineData("(define (f n) (if (f n) 1 2)) (f 1)")]            // an if test
    [InlineData("(define (f n) (f n) 'after) (f 1)")]              // not the last body expression
    [InlineData("(define (f n) (define x (f n)) x) (f 1)")]        // a definition's value
    [InlineData("(define (f n) ((f n))) (f 1)")]                   // the function being called
    public void OtherCalls_StillCountTowardsTheDepthLimit(string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(50, source));
        Assert.Equal("Call depth exceeded 50", error.Detail);
    }

    [Fact]
    public void TheDepthLimitIsExact()
    {
        const string nest = "(define (nest n) (if (= n 1) 'ok (first (list (nest (- n 1))))))";
        Assert.Equal("ok", Eval(5, nest + "(nest 5)"));
        Assert.Throws<EvalException>(() => Eval(5, nest + "(nest 6)"));
    }

    [Fact]
    public void NestedCallsInsideATailLoop_ReleaseTheirDepth() =>
        Assert.Equal("done", Eval(2,
            "(define (id x) x) (define (f n) (if (= n 0) 'done (f (id (- n 1))))) (f 10000)"));

    [Fact]
    public void EachTailCall_GetsItsOwnScope() =>
        Assert.Equal("(1 2 3)", Eval(10, """
            (define (make n acc) (if (= n 0) acc (make (- n 1) (cons (lambda () n) acc))))
            (define (call-all fs) (if (empty? fs) '() (cons ((first fs)) (call-all (rest fs)))))
            (call-all (make 3 '()))
            """));

    [Fact]
    public void AWrongArgumentCountInATailCall_ReportsThatCall()
    {
        var error = Assert.Throws<EvalException>(() => Eval(10, "(define (g x) x)\n(define (f)\n  (g 1 2))\n(f)"));
        Assert.Equal(new SourcePosition(3, 3), error.Position);
    }
}
