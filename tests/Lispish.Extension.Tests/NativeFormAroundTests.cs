namespace Lispish.Extension.Tests;

/// <summary>A native form where code is walked without being run: macro expansion and async functions.</summary>
public class NativeFormAroundTests
{
    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Fact]
    public void MacrosAreExpandedWhereThePartsSayThereIsCode() => Assert.Equal(
        "(for-range (i (+ 0 0) (+ 3 3)) :by (+ 1 1) (+ i i) (until (+ i i)) (then (+ i i)))",
        Run("(defmacro twice (x) `(+ ,x ,x))\n"
            + "(macroexpand-all '(for-range (i (twice 0) (twice 3)) :by (twice 1) (twice i) (until (twice i)) "
            + "(then (twice i))))"));

    [Fact]
    public void TheNameThatIsBoundHidesAMacroOfTheSameName() => Assert.Equal(
        "(for-range (m 0 3) (m 1) (then (m 1)))",
        Run("(defmacro m (x) `(list ,x))\n(macroexpand-all '(for-range (m 0 3) (m 1) (then (m 1))))"));

    [Fact]
    public void AMacroMayWriteIt() => Assert.Equal("3",
        Run("(defmacro last-of (n) `(for-range (i# 0 ,n) (until (= i# (- ,n 1))) (then (+ i# 1))))\n(last-of 3)"));

    [Fact]
    public void ItsValuesAreAwaitedBeforeItIsRun() => Assert.Equal("(2 4)", Run(
        "(define-async (later x) (delay-async 1) x)\n"
        + "(define-async (f)\n  (define seen (atom (list)))\n"
        + "  (for-range (i (await (later 4)) (await (later 0))) :by (await (later -2))\n"
        + "    (swap! seen (lambda (l) (cons i l))))\n  (deref seen))\n(await (f))"));

    [Theory]
    [InlineData("(define-async (f) (for-range (i 0 3) (await (delay-async 1))))\n(await (f))")]
    [InlineData("(define-async (f) (for-range (i 0 3) (until (await (delay-async 1))) i))\n(await (f))")]
    [InlineData("(define-async (f) (for-range (i 0 3) (then (await (delay-async 1)))))\n(await (f))")]
    public void AnAwaitInWhatItEvaluatesItselfIsRefused(string source)
    {
        var error = Assert.Throws<EvalException>(() => Run(source));
        Assert.Equal("await is not supported inside for-range yet", error.Detail);
        Assert.Equal("for-range cannot wait for this", error.Diagnostic.Primary!.Text);
    }

    [Fact]
    public void AMistakeInHowItIsWrittenIsReportedBeforeAnythingIsAwaited()
    {
        var error = Assert.Throws<EvalException>(() => Run(
            "(define-async (f) (for-range (i (await (delay-async 60000)))) 1)\n(await (f))"));
        Assert.Equal("for-range: to is missing from the range", error.Detail);
    }

    [Fact]
    public void AnAsyncFunctionRunsOneThatHasNoAwaitInIt() => Assert.Equal(":done", Run(
        "(define (down n) (for-range (i 0 0) (then (if (= n 0) :done (down (- n 1))))))\n"
        + "(define-async (start) (delay-async 1) (for-range (i 0 1) i) (down 100000))\n(await (start))"));

    [Fact]
    public void AStepLimitStopsOneThatGoesRound()
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        evaluator.LimitSteps(1000);
        Assert.Throws<StepLimitExceeded>(() => evaluator.EvalAll("(for-range (i 0 100000000) i)"));
    }
}
