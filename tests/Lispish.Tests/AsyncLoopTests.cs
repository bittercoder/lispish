namespace Lispish.Tests;

public partial class AsyncTests
{
    [Theory]
    [InlineData("(doseq (x '(1 2 3)) (note (await (later x)))) " + Logged, "(1 2 3)")]
    [InlineData("(dotimes (i 3) (note (await (later i)))) " + Logged, "(0 1 2)")]
    [InlineData("(define n 0) (while (< n 3) (note (await (later n))) (set! n (+ n 1))) " + Logged, "(0 1 2)")]
    [InlineData("(define n 0) (while (< n 2) (pause n) (set! n (+ n 1))) " + Logged, "(0 1)")]
    [InlineData("(dotimes (i 3 (note (await (later i)))) (note i)) " + Logged, "(0 1 2 3)")]
    [InlineData("(doseq (x '(1)) (await (A:Done)))", "nil")]
    [InlineData("(dotimes (i 2) (await (A:Done)))", "nil")]
    [InlineData("(doseq (x nil) (await (undefined)))", "nil")]
    [InlineData("(dotimes (i 0) (await (undefined)))", "nil")]
    [InlineData("(doseq (x (await (later '(1 2)))) (note x)) " + Logged, "(1 2)")]
    [InlineData("(dotimes (i (await (later 2))) (note i)) " + Logged, "(0 1)")]
    [InlineData("(doseq (x (await (later '(1 2)))) (note (await (later x)))) " + Logged, "(1 2)")]
    [InlineData("(doseq (x '(1 2)) (note x) (note (await (later x)))) (note 3) " + Logged, "(1 1 2 2 3)")]
    // the names the macro uses do not hide those of the program
    [InlineData("(let (limit 2 loop 3 items 4) (dotimes (i limit) (note (await (later (+ i loop items))))) " + Logged + ")",
        "(7 8)")]
    [InlineData("(doseq (x '(1 2)) (dotimes (i x) (note (await (later i))))) " + Logged, "(0 0 1)")]
    // the await only appears when a macro inside is expanded
    [InlineData("(doseq (x '(1 2)) (pause x)) " + Logged, "(1 2)")]
    [InlineData("(dotimes (i 2) (when true (pause i))) " + Logged, "(0 1)")]
    [InlineData("(doseq (x '(1 2)) (doseq (y '(3)) (pause (+ x y)))) " + Logged, "(4 5)")]
    [InlineData("(doseq (when '(1)) (pause when)) " + Logged, "(1)")]
    [InlineData("(doseq (x '(1 2)) (try (await (A:Fails)) (catch System.InvalidOperationException e (note x)))) "
        + Logged, "(1 2)")]
    [InlineData("(define s (new System.Collections.Generic.List<System.String>)) "
        + "(doseq (x '(1 2)) (using (a (new Lispish.Tests.AsyncDisposed s \"a\")) (note (await (later x))))) "
        + "(note (.Count s)) " + Logged, "(1 2 2)")]
    public async Task Loops_CanAwait(string body, string expected) =>
        Assert.Equal(expected, await Eval(
            // a log that takes numbers
            $"{Logging}(define log (new System.Collections.Generic.List<System.Object>)) (defmacro pause (v) `(note (await (later ,v)))) (define-async (f) {body}) (f)"));

    [Theory]
    [InlineData("(doseq (x (take 20000 (numbers 0))) (await (A:Done)))")]
    [InlineData("(dotimes (i 20000) (await (A:Value i)))")]
    [InlineData("(dotimes (i 20000) (await (A:Done))) nil")] // not in tail position
    [InlineData("(dotimes (i 20000) (await (A:LaterDone)))")]
    [InlineData("(doseq (x (take 20000 (numbers 0))) (await (A:Later x)))")]
    public async Task LongLoops_WithAwait_DoNotNest(string body) =>
        Assert.Equal("nil", await Eval(
            $"(define (numbers n) (lazy-seq (cons n (numbers (+ n 1))))) (define-async (f) {body}) (f)", maxDepth: 5));

    [Theory]
    [InlineData("(define (f) (doseq (x '(1)) (await (A:Done)))) (f)")]
    public void ALoopThatAwaits_OutsideAnAsyncFunction_IsAnError(string source)
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(() => Run(own, Setup + source));
        Assert.StartsWith(Outside, error.Detail);
    }

    [Fact]
    public async Task ALoop_IsLookedAtAgain_WhenAMacroIsDefinedAgain()
    {
        using var evaluator = new Evaluator();
        Run(evaluator, Setup + "(defmacro m () 1) (define-async (f) (dotimes (i 1) (m)))");
        await TaskFrom(evaluator, "(f)");
        Run(evaluator, "(defmacro m () '(await (A:Later 2)))");
        await TaskFrom(evaluator, "(f)");
    }

    [Theory]
    [InlineData("(.Count (doto (new System.Collections.Generic.List<System.Object>) (.Add (await (later 1)))))", "1")]
    [InlineData("(if-let (x (await (later nil))) 1 (await (later 2)))", "2")]
    [InlineData("(when-let (x (await (later 1))) (+ x (await (later 2))))", "3")]
    public async Task OtherBindingMacros_CanAwait(string body, string expected) =>
        Assert.Equal(expected, await Eval($"{Logging}(define-async (f) {body}) (f)"));

    [Theory]
    [InlineData("(awaits? '(do (await x)))", "true")]
    [InlineData("(awaits? '(do (when x (await x))))", "true")]
    [InlineData("(awaits? '(do (using (a b) c)))", "false")]
    [InlineData("(awaits? '(do (lambda () (await x))))", "false")]
    public void Awaits_SaysWhetherCodeHasAnAwait(string source, string expected)
    {
        using var own = new Evaluator();
        Assert.Equal(expected, Run(own, source).ToSyntax());
    }
}
