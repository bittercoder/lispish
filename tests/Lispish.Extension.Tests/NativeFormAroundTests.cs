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

public class NativeFormAwaitedValueTests
{
    private static readonly NativeForm Pick = new()
    {
        Signature = "(pick x y [:or fallback])",
        Doc = "Lists what it was given.",
        Example = "(pick 1 2)",
        Parts = [FormPart.Value("x"), FormPart.Value("y"), FormPart.Option(":or", PartRole.Value)],
        Run = static (_, _) => Step.Value(NilValue.Instance)
    };

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(Pick with
        {
            Run = static (_, call) => Step.Value(new StringValue(string.Join(' ',
                call["x"].Value.ToSyntax(), call["y"].Value.ToSyntax(), call.Find(":or")?.Value.ToSyntax() ?? "-")))
        });
        return ((StringValue)evaluator.EvalAll(source)).Value;
    }

    [Theory]
    [InlineData("(pick (await (k)) 2)", ":or 2 -")]
    [InlineData("(pick (await (k)) 2 :or 3)", ":or 2 3")]
    [InlineData("(pick 1 2 :or (await (k)))", "1 2 :or")]
    public void AKeywordThatAValueComesToIsNotReadAsAnOption(string call, string given) => Assert.Equal(given,
        Run($"(define-async (k) :or)\n(define-async (f) {call})\n(await (f))"));

    [Fact]
    public void ValuesAreAwaitedInTheOrderWritten() => Assert.Equal("1 2 3", Run(
        "(define seen (mutable-dict (\"n\" 0)))\n"
        + "(define-async (k) (delay-async 1) (set! (.Item seen \"n\") (+ (get seen \"n\") 1)) (get seen \"n\"))\n"
        + "(define-async (f) (pick (await (k)) (await (k)) :or (await (k))))\n(await (f))"));
}

public class NativeFormRepeatingOptionTests
{
    [Fact]
    public void AnOptionThatRepeatsMayBeGivenAgain()
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(new NativeForm
        {
            Signature = "(tags [:tag value...])",
            Doc = "Lists its tags.",
            Example = "(tags :tag 1 :tag 2)",
            Parts = [FormPart.Option(":tag", PartRole.Value) with { Repeats = true }],
            Run = static (_, call) => Step.Value(new StringValue(
                string.Join(' ', call.All(":tag").Select(t => t.Value.ToSyntax()))))
        });

        Assert.Equal("\"1 2\"", evaluator.EvalAll("(tags :tag 1 :tag 2)").ToSyntax());
    }
}

public class NativeFormNestedGroupTests
{
    [Fact]
    public void WhatAGroupInsideAGroupBindsIsBoundInTheBody()
    {
        using var evaluator = new Evaluator();
        evaluator.DefineForm(new NativeForm
        {
            Signature = "(nest ((name) x) body...)",
            Doc = "Binds the name in the body.",
            Example = "(nest ((n) 1) n)",
            Parts =
            [
                FormPart.Group("outer", FormPart.Group("inner", FormPart.Binds("name")), FormPart.Value("x")),
                FormPart.Code("body...")
            ],
            Run = static (_, _) => Step.Value(NilValue.Instance)
        });

        Assert.Equal("(nest ((m) 1) (m 2))", evaluator.EvalAll(
            "(defmacro m (x) :expanded)\n(macroexpand-all '(nest ((m) 1) (m 2)))").ToSyntax());
    }
}
