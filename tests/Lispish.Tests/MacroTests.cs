using Lispish;

namespace Lispish.Tests;

/// <summary><c>(defmacro name (parameter...) body...)</c> defines a macro: its arguments are passed unevaluated, and
/// what it returns is evaluated in its place.</summary>
public class MacroTests
{
    private static string Eval(string source, int maxDepth = 10_000)
    {
        using var evaluator = new Evaluator { MaxCallDepth = maxDepth };
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private const string Unless = "(defmacro unless2 (test & body) `(if ,test nil (do ,@body))) ";

    [Theory]
    [InlineData("(unless2 false 1 2)", "2")]
    [InlineData("(unless2 true (undefined))", "nil")] // arguments are not evaluated unless the expansion does
    [InlineData("(define x 1) (unless2 false (define x 2)) x", "2")] // the expansion runs where the call is
    public void EvaluatesTheExpansion(string source, string expected) => Assert.Equal(expected, Eval(Unless + source));

    [Theory]
    [InlineData("(defmacro m () 1)", "m")]
    [InlineData("(defmacro m () 1) m", "#<macro m>")]
    [InlineData("(defmacro m () (cons '+ '(1 2))) (m)", "3")]
    [InlineData("(defmacro m (x) (cons 'list (map (lambda (n) n) x))) (m (1 2))", "(1 2)")] // built lazily
    [InlineData("(defmacro m () 1) (let (m (lambda () 2)) (m))", "2")] // a local binding hides a macro
    [InlineData("(let () (defmacro m () 1) (m))", "1")]
    // parameters can take apart a list
    [InlineData("(defmacro each ((x coll) & body) `(map (lambda (,x) ,@body) ,coll)) (each (n '(1 2)) (* n 10))", "(10 20)")]
    [InlineData("(defmacro m ((a (b & c)) d) `'(,a ,b ,c ,d)) (m (1 (2 3 4)) 5)", "(1 2 (3 4) 5)")]
    public void Defines(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void ExpansionHappensOnceForEachCallSite()
    {
        // The second gensym comes straight after the one that f's first call made.
        var result = Eval("""
            (defmacro m () (gensym) 1)
            (define (f) (m))
            (f)
            (define a (gensym "g"))
            (f) (f)
            (list a (gensym "g"))
            """);
        var numbers = result.Trim('(', ')').Split(' ').Select(s => int.Parse(s.Split("__")[1])).ToArray();
        Assert.Equal(numbers[0] + 1, numbers[1]);
    }

    [Fact]
    public void RedefiningAMacroChangesFunctionsThatUseIt() => Assert.Equal(
        "(1 2)", Eval("(defmacro m () 1) (define (f) (m)) (define a (f)) (defmacro m () 2) (list a (f))"));

    [Fact]
    public void AnExpansionInTailPositionIsATailCall() => Assert.Equal(
        "done",
        Eval("(defmacro when-more (n x) `(if (< ,n 1) 'done ,x)) (define (f n) (when-more n (f (- n 1)))) (f 100000)",
            maxDepth: 1));

    [Theory]
    [InlineData("(defmacro)", "defmacro expects (defmacro name (parameter...) body...)")]
    [InlineData("(defmacro m x 1)", "defmacro expects (defmacro name (parameter...) body...)")]
    [InlineData("(defmacro if (x) x)", "if is a reserved name, so nothing else can be called it")]
    [InlineData("(defmacro m (x x) 1)", "Duplicate parameter: x")]
    [InlineData("(defmacro m (1) 1)", "Parameters must be symbols or lists, got 1")]
    [InlineData("(defmacro m (x) 1) (m)", "The macro m takes 1 argument(s) but was given 0")]
    [InlineData("(defmacro m ((a b)) 1) (m 5)", "The macro m expects (a b) here, but was given 5")]
    [InlineData("(defmacro m ((a b)) 1) (m (5))", "The macro m takes 2 argument(s) for (a b) but was given 1")]
    [InlineData("(defmacro m () '(m)) (define (f) (+ 1 (m))) (m)", "Macro expansion of m does not end")]
    [InlineData("(defmacro m () '(+ 1 (m))) (m)", "Macro expansion of m does not end")]
    [InlineData("(defmacro m () 1) (apply m ())", "apply: expected a function, got #<macro m>")]
    public void ReportsMistakes(string source, string message) =>
        Assert.StartsWith(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);
}
