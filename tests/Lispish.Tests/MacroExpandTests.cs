using Lispish;

namespace Lispish.Tests;

/// <summary><c>macroexpand-1</c>, <c>macroexpand</c> and <c>macroexpand-all</c> show what code a macro makes.</summary>
public class MacroExpandTests
{
    private const string Macros =
        "(defmacro inc2 (x) `(+ ,x 1)) (defmacro twice (x) `(inc2 (inc2 ,x))) (defmacro again (x) `(twice ,x)) ";

    private static string Eval(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(Macros + source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(macroexpand-1 '(again 5))", "(twice 5)")]
    [InlineData("(macroexpand '(again 5))", "(+ (inc2 5) 1)")] // until the whole form is not a macro call
    [InlineData("(macroexpand-all '(again 5))", "(+ (+ 5 1) 1)")]
    [InlineData("(macroexpand-1 '(list (inc2 1)))", "(list (inc2 1))")] // only the whole form
    [InlineData("(macroexpand 5)", "5")]
    [InlineData("(macroexpand-all '(list (inc2 1) '(inc2 2) `(inc2 ,(inc2 3))))",
        "(list (+ 1 1) '(inc2 2) `(inc2 ,(+ 3 1)))")]
    // names being bound are not calls
    [InlineData("(macroexpand-all '(let (inc2 (inc2 1)) inc2))", "(let (inc2 (+ 1 1)) inc2)")]
    [InlineData("(macroexpand-all '(lambda (inc2 x) (inc2 x)))", "(lambda (inc2 x) (+ x 1))")]
    [InlineData("(macroexpand-all '(define (inc2 x) (inc2 x)))", "(define (inc2 x) (+ x 1))")]
    // a local macro is seen
    [InlineData("(let () (defmacro m () 1) (macroexpand '(m)))", "1")]
    public void Expands(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void TheReplLaysOutAnExpansion()
    {
        var output = new StringWriter();
        Repl.Run(new StringReader("""
            (defmacro m (n) `(let (limit ,n) (map (lambda (index) (+ index limit 1000000)) (list 1 2 3 4 5 6 7 8))))
            (defmacro each (x) `(let (,'a ,x) (list ,'a ,'a)))
            (macroexpand-1 '(each 1))
            (macroexpand-1 '(m 10))
            """), output);
        var text = output.ToString();
        Assert.Contains("(let (a 1)\n  (list a a))", text);
        Assert.Contains("""
            (let (limit 10)
              (map
                (lambda (index) (+ index limit 1000000))
                (list 1 2 3 4 5 6 7 8)))
            """, text);
    }
}
