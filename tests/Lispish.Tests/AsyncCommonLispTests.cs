namespace Lispish.Tests;

public partial class AsyncTests
{
    private const string ClRequire = "(require lispish.common-lisp :refer (dolist dotimes return))\n";

    [Theory]
    [InlineData("(dolist (x '(1 2 3)) (note (await (later x)))) " + Logged, "(1 2 3)")]
    [InlineData("(dolist (x '(1 2 3)) (note (await (later x))) (when (= x 2) (return x))) " + Logged, "(1 2)")]
    [InlineData("(dotimes (i 3) (note (await (later i)))) " + Logged, "(0 1 2)")]
    [InlineData("(dotimes (i 5) (note (await (later i))) (when (= i 2) (return i))) " + Logged, "(0 1 2)")]
    public async Task CommonLispLoopsAwaitAndReturn(string body, string expected) =>
        Assert.Equal(expected, await Eval($"{Logging}(define log (new System.Collections.Generic.List<System.Object>))\n{ClRequire}(define-async (f) {body}) (f)"));
}
