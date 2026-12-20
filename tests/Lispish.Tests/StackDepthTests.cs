namespace Lispish.Tests;

// A host whose stack is small, as a browser's is, runs out of it long before the depth limit is reached.
public class StackDepthTests
{
    private static string ErrorOnSmallStack(string source)
    {
        var message = "";
        var thread = new Thread(() =>
        {
            try
            {
                using var own = new Evaluator();
                own.EvalAll(source);
            }
            catch (EvalException e)
            {
                message = e.Detail;
            }
        }, maxStackSize: 1024 * 1024);
        thread.Start();
        thread.Join();
        return message;
    }

    [Theory]
    [InlineData("(define (deep n) (+ 1 (deep n))) (deep 1)")]
    [InlineData("(define (deep n) (when true (+ 1 (deep n)))) (deep 1)")]
    public void RunningOutOfStack_IsNotReportedAsTheDepthLimit(string source) =>
        Assert.Matches(@"^The stack is full after \d+ nested calls\. Recursion that is not a tail call ", ErrorOnSmallStack(source));

    [Fact]
    public void MacroThatExpandsWithoutEnd_IsStillSaidNotToEnd() =>
        Assert.StartsWith("Macro expansion of forever does not end",
            ErrorOnSmallStack("(defmacro forever () `(+ 1 (forever))) (forever)"));

    [Theory]
    [InlineData("(defmacro forever () `(+ 1 (forever))) (define (f) (forever)) (f)")]
    [InlineData("(defmacro forever () `(+ 1 (forever))) (define (f) (forever)) (define (g) (+ 1 (f))) (g)")]
    public void MacroThatExpandsWithoutEndInAFunction_IsStillSaidNotToEnd(string source) =>
        Assert.StartsWith("Macro expansion of forever does not end", ErrorOnSmallStack(source));
}
