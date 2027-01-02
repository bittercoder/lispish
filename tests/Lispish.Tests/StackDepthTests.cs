namespace Lispish.Tests;

// A host whose stack is small, as a browser's is, runs out of it long before the depth limit is reached.
public class StackDepthTests
{
    private static string ErrorOnSmallStack(string source, int stack = 1024 * 1024)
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
        }, maxStackSize: stack);
        thread.Start();
        thread.Join();
        return message;
    }

    [Theory]
    [InlineData("(defn deep [n] (+ 1 (deep n))) (deep 1)")]
    [InlineData("(defn deep [n] (when true (+ 1 (deep n)))) (deep 1)")]
    public void RunningOutOfStack_IsNotReportedAsTheDepthLimit(string source) =>
        Assert.Matches(@"^The stack is full after \d+ nested calls\. Recursion that is not a tail call ", ErrorOnSmallStack(source));

    [Fact]
    public void MacroThatExpandsWithoutEnd_IsStillSaidNotToEnd() =>
        Assert.StartsWith("Macro expansion of forever does not end",
            ErrorOnSmallStack("(defmacro forever [] `(+ 1 (forever))) (forever)"));

    [Theory]
    [InlineData("(defmacro forever [] `(+ 1 (forever))) (defn f [] (forever)) (f)")]
    [InlineData("(defmacro forever [] `(+ 1 (forever))) (defn f [] (forever)) (defn g [] (+ 1 (f))) (g)")]
    public void MacroThatExpandsWithoutEndInAFunction_IsStillSaidNotToEnd(string source) =>
        Assert.StartsWith("Macro expansion of forever does not end", ErrorOnSmallStack(source));

    // Which check finds the stack full first depends on how big the frames are, which is the JIT's choice. A page more or
    // less of stack moves where that is, so each of them is the first for some size.
    [Theory]
    [InlineData("(defmacro forever [] `(+ 1 (forever))) (forever)")]
    [InlineData("(defmacro forever [] `(+ 1 (+ 2 (forever)))) (forever)")]
    [InlineData("(defmacro forever [] `(+ 1 (forever))) (defn f [] (forever)) (f)")]
    [InlineData("(defn one [] 1) (defmacro forever [] (let [n (one)] `(+ ~n (forever)))) (defn f [] (forever)) (f)")]
    [InlineData("(defmacro forever [] `(when true (+ 1 (forever)))) (defn f [] (forever)) (f)")]
    public void MacroThatExpandsWithoutEnd_IsSaidNotToEndWhereverTheStackRunsOut(string source)
    {
        var said = Enumerable.Range(0, 64)
            .Select(pages => ErrorOnSmallStack(source, (768 + 4 * pages) * 1024))
            .Select(message => message.Split(" (")[0])
            .Distinct();

        Assert.Equal(["Macro expansion of forever does not end"], said);
    }

    // A level of this is three evaluations deep, so a stack this small holds few expansions, as one with the larger
    // frames of another platform does at the sizes above.
    [Theory]
    [InlineData("(defmacro forever [] `(+ 1 (+ 2 (forever)))) (forever)")]
    [InlineData("(defmacro forever [] `(+ 1 (+ 2 (+ 3 (+ 4 (forever)))))) (forever)")]
    [InlineData("(defmacro forever [] `(+ 1 (+ 2 (+ 3 (+ 4 (+ 5 (+ 6 (+ 7 (forever))))))))) (defn f [] (forever)) (f)")]
    [InlineData("(defmacro a [] `(+ 1 (b))) (defmacro b [] `(+ 2 (a))) (a)", "a|b")]
    public void MacroThatExpandsWithoutEnd_IsSaidNotToEndOnAVerySmallStack(string source, string macro = "forever")
    {
        var said = Enumerable.Range(0, 32)
            .Select(pages => ErrorOnSmallStack(source, (384 + 4 * pages) * 1024))
            .Select(message => message.Split(" (")[0])
            .Distinct();

        Assert.All(said, message => Assert.Matches($"^Macro expansion of ({macro}) does not end$", message));
    }

    // A program's macro that is nested in a function that recurses too deeply is not what does not end.
    [Fact]
    public void DeepRecursionThroughAMacroWrittenTwiceIsTheStackBeingFull() =>
        Assert.StartsWith("The stack is full after",
            ErrorOnSmallStack("(defmacro one-more [x] `(+ 1 ~x)) (defn deep [n] (one-more (one-more (deep n)))) (deep 1)"));
}
