namespace Lispish.Extension.Tests;

public class OtherFormTests
{
    private static Evaluator Make()
    {
        var evaluator = new Evaluator();
        evaluator.DefineForm(OtherForms.WithAll);
        evaluator.DefineForm(OtherForms.TwiceOver);
        evaluator.DefineForm(ForRange.Form);
        evaluator.DefineForm(OtherForms.DefTwice);
        return evaluator;
    }

    private static string Run(string source)
    {
        using var evaluator = Make();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private static EvalException Failing(string source)
    {
        using var evaluator = Make();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
    }

    [Theory]
    [InlineData("(with-all (x 1 y 2) (+ x y))", "3")]
    [InlineData("(with-all () 1)", "1")]
    [InlineData("(define x 10) (with-all (x 1 y x) y)", "10")]
    [InlineData("(twice-over (lambda (n) (* n n)) 3)", "81")]
    [InlineData("(twice-over inc 1)", "3")]
    [InlineData("(def-twice width 21) (+ width 1)", "43")]
    public void TheyEvaluate(string source, string result) => Assert.Equal(result, Run(source));

    [Theory]
    [InlineData("(with-all [x 1 y 2] (+ x y))", "3")]
    [InlineData("(with-all [] 1)", "1")]
    [InlineData("(def a (atom 0)) (for-range [i 0 3] (swap! a + i)) @a", "3")]
    [InlineData("(def-twice width 21) (for-range [i 0 2 ] (then [i width]))", "#(2 42)")]
    public void ABindingListMayBeAVector(string source, string result) => Assert.Equal(result, Run(source));

    [Fact]
    public void AnAsyncFunctionMayAwaitInsideABindingVector() => Assert.Equal(
        "1",
        Run("(defn-async f [] (with-all [x (await (System.Threading.Tasks.Task:FromResult 1))] x)) (.Result (f))"));

    // What the docs say of editing help, through the public surface alone.
    [Fact]
    public void TheEvaluatorsOwnFormatterIndentsTheBody() => Assert.Equal(
        "\"(for-range (i 0 3)\\n  (print i))\\n\"",
        Run("(format-code \"(for-range (i 0 3)\\n(print i))\")"));

    [Fact]
    public void CompletionAndSignatureHelpReadTheParts()
    {
        using var evaluator = Make();
        const string source = "(for-range (index 0 3) (print ind";
        Assert.Contains("index", new Completer(evaluator).Complete(source, source.Length).Items);
        var line = new SignatureHelper(evaluator).At("(for-range (i 0 3) ", 19)!;
        Assert.Equal(2, line.Active);
    }

    [Fact]
    public void AValueIsExpandedWhereTheNamesAreNotYetBound() => Assert.Equal(
        "(with-all (m 1 y (list 2)) (m y))",
        Run("(defmacro m (x) `(list ,x))\n(macroexpand-all '(with-all (m 1 y (m 2)) (m y)))"));

    [Fact]
    public void TheValuesOfTuplesAreAwaited() => Assert.Equal("3", Run(
        "(define-async (later x) (delay-async 1) x)\n"
        + "(define-async (f) (with-all (a (await (later 1)) b (await (later 2))) (+ a b)))\n(await (f))"));

    [Theory]
    [InlineData("(with-all (x 1 y) x)", "with-all: value is missing from the last of pairs", "value is missing after this")]
    [InlineData("(with-all x x)", "with-all: pairs is a list, not x", "this is not a list, as (name value...) is")]
    [InlineData("(with-all (1 2) 3)", "with-all: expected a name to bind, got 1", "this is not a name")]
    [InlineData("(with-all (x 1))", "with-all: body is missing from with-all", "body is missing from with-all")]
    public void TuplesWrittenWronglyAreReported(string source, string message, string label)
    {
        var error = Failing(source);
        Assert.Equal(message, error.Detail);
        Assert.Equal(label, error.Diagnostic.Primary!.Text);
    }

    [Fact]
    public void CallingWhatIsNotAFunctionUnderlinesIt()
    {
        var error = Failing("(twice-over 5 1)");
        Assert.Equal("twice-over: cannot call 5, which is not a function (line 1, column 13)", error.Message);
        Assert.Equal("this is an Integer", error.Diagnostic.Primary!.Text);
        Assert.Equal("Give twice-over a function, such as (lambda (x) x).", error.Diagnostic.Hint);
    }

    [Fact]
    public void AnErrorInWhatIsCalledIsShownWhereItHappened()
    {
        var error = Failing("(define (bad n)\n  (first n))\n(twice-over bad 1)");
        Assert.Equal(2, error.Position.Line);
    }

    [Fact]
    public void CallingAFunctionWithTheWrongNumberOfArgumentsIsReportedAtTheForm()
    {
        var error = Failing("(twice-over (lambda (a b) a) 1)");
        Assert.Equal((1, 1), (error.Position.Line, error.Position.Column));
    }

    [Theory]
    [InlineData("(for-range (i 0 100000000000000000000) i)", "this is too large")]
    [InlineData("(for-range (i -100000000000000000000 0) i)", "this is too small")]
    public void ABigIntegerIsSaidToBeOutOfRange(string source, string label)
    {
        var error = Failing(source);
        Assert.Equal("Number out of range", error.Diagnostic.Title);
        Assert.StartsWith(label, error.Diagnostic.Primary!.Text);
    }

    [Theory]
    [InlineData("(for-range (i 0 3) (thne i))", "thne", "then")]
    [InlineData("(for-range (i 0 3) (untill (= i 1)) i)", "untill", "until")]
    public void AMisspelledClauseIsReported(string source, string written, string meant)
    {
        var error = Failing(source);
        Assert.Equal($"for-range: unknown clause {written}", error.Detail);
        Assert.Equal($"Did you mean {meant}?", error.Diagnostic.Hint);
        Assert.Single(error.Diagnostic.Fixes);
    }

    [Theory]
    [InlineData("(define (thne x) x) (for-range (i 0 1) (thne i))")]
    [InlineData("(for-range (i 0 1) (define (thne x) x) (thne i))")]
    [InlineData("(for-range (i 0 1) (let (thne inc) (thne i)))")]
    public void AFunctionWhoseNameIsNearAClauseIsStillCalled(string source) => Assert.Equal("nil", Run(source));

    [Fact]
    public void TheHintForAnAwaitInCodeDoesNotSayToHoistWhatChanges() => Assert.StartsWith(
        "for-range decides when this runs",
        Failing("(define-async (f) (for-range (i 0 3) (await (later i))))\n(await (f))").Diagnostic.Hint);
}
