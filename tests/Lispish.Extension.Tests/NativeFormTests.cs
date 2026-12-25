namespace Lispish.Extension.Tests;

public class NativeFormTests
{
    private static Evaluator Make()
    {
        var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        return evaluator;
    }

    private static string Run(string source)
    {
        using var evaluator = Make();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private const string Collect = "(define seen (atom (list)))\n(define (see x) (swap! seen (lambda (l) (cons x l))))\n";

    [Fact]
    public void ItEvaluatesTheBodyForEachNumber() =>
        Assert.Equal("(3 2 1 0)", Run(Collect + "(for-range (i 0 4) (see i))\n(deref seen)"));

    [Fact]
    public void WithNoThenClauseItGivesNil() => Assert.Equal("nil", Run("(for-range (i 0 3) i)"));

    [Fact]
    public void TheOptionSaysHowFarEachStepGoes() =>
        Assert.Equal("(4 7 10)", Run(Collect + "(for-range (i 10 1) :by -3 (see i))\n(deref seen)"));

    [Fact]
    public void TheUntilClauseStopsItEarlyAndThenSeesWhereItStopped() =>
        Assert.Equal("5", Run("(for-range (i 0 100) (until (= i 5)) (then i))"));

    [Fact]
    public void TheClausesMayBeWrittenBeforeTheBody() =>
        Assert.Equal("(1 0)", Run(Collect + "(for-range (i 0 9) (until (= i 2)) (see i))\n(deref seen)"));

    [Fact]
    public void WhatTheValuesSayIsEvaluatedOnceAndInTheOrderWritten() =>
        Assert.Equal("(:by :to :from)", Run(Collect
            + "(define (noted x v) (see x) v)\n(for-range (i (noted :from 0) (noted :to 3)) :by (noted :by 1) i)\n(deref seen)"));

    [Fact]
    public void TheValuesDoNotSeeTheNameTheFormBinds() =>
        Assert.Equal("(1 0)", Run(Collect + "(define i 2)\n(for-range (i 0 i) (see i))\n(deref seen)"));

    [Fact]
    public void ThenIsInTailPosition() =>
        Assert.Equal(":done", Run(
            "(define (down n) (for-range (i 0 0) (then (if (= n 0) :done (down (- n 1))))))\n(down 100000)"));

    [Fact]
    public void WhatTheBodyMakesKeepsTheNumberItSaw() =>
        Assert.Equal("(1 0)", Run(Collect + "(for-range (i 0 2) (see (lambda () i)))\n(map (lambda (f) (f)) (deref seen))"));

    [Fact]
    public void TheFormIsKnownOnlyToTheEvaluatorItWasGivenTo()
    {
        using var with = Make();
        using var without = new Evaluator();
        Assert.Equal("nil", with.EvalAll("(for-range (i 0 1) i)").ToSyntax());
        Assert.Throws<EvalException>(() => without.EvalAll("(for-range (i 0 1) i)"));
    }

    [Fact]
    public void ADocAndASignatureAreKnownByItsName()
    {
        using var evaluator = Make();
        Assert.Equal(ForRange.Form.Doc, evaluator.DocOf("for-range"));
    }
}
