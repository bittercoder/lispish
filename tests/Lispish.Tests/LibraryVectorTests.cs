namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class LibraryVectorTests
{
    private static string Eval(string text)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(text).ToSyntax();
    }

    [Theory]
    [InlineData("(define c (chan 1)) (>! c 4) (select ((<! c) [v from] (if (equals from c) v 0)))", "4")]
    [InlineData("(defserver s (init [a] a) (call :get state (reply state state))) (define p (spawn s 3)) (.Result (call p :get))", "3")]
    [InlineData("(match (list 1 2) [a b] (+ a b))", "3")]
    [InlineData("(match [1 2 3] [a & more] more)", "(2 3)")]
    [InlineData("(match (list) [] :none [a & _] a)", ":none")]
    [InlineData("(match (list 1) [] :none [a & _] a)", "1")]
    [InlineData("(match (list 1 (list 2)) [a [b]] b)", "2")]
    [InlineData("(define-async (f) (match 1 n (let [x (await (System.Threading.Tasks.Task:FromResult n))] x))) (.Result (f))", "1")]
    public void LibraryFormsTakeVectors(string code, string result) => Assert.Equal(result, Eval(code));
}
