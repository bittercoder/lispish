using System.Runtime.CompilerServices;
using Lispish;

namespace Lispish.Tests;

/// <summary>What a program can tell about the scopes of calls and of <c>let</c>, however they are held.</summary>
public sealed class ScopeTests : IDisposable
{
    private readonly Evaluator _evaluator = new();

    public void Dispose() => _evaluator.Dispose();

    private string Run(string source) => _evaluator.EvalAll(source).ToSyntax();

    [Theory]
    [InlineData("(define (f a) (set! a (+ a 1)) a) (define x 1) (list (f x) x)", "(2 1)")]
    // Each call has names of its own, whatever another call of the function defined.
    [InlineData("(define (f a) (when a (define b 2)) (if a b :none)) (list (f true) (f false))", "(2 :none)")]
    [InlineData("(define b 0) (define (f a) (when a (define b 2)) b) (list (f true) (f false) b)", "(2 0 0)")]
    [InlineData("(define (f a) (define b (+ a 1)) (define c (+ b 1)) (list a b c)) (list (f 1) (f 5))",
        "((1 2 3) (5 6 7))")]
    [InlineData("(define (f a) (define a 9) a) (list (f 1) (f 2))", "(9 9)")]
    [InlineData("(define (f a b c d) (define e 5) (define g 6) (define h 7) (define i 8) (define j 9) (define k 10) "
                + "(set! a 0) (list a b c d e g h i j k)) (list (f 1 2 3 4))", "((0 2 3 4 5 6 7 8 9 10))")]
    [InlineData("(define (f a b c d e g h i j) (set! j (+ j a)) (list a j)) (f 1 2 3 4 5 6 7 8 9)", "(1 10)")]
    [InlineData("(define (make n) (list (lambda () n) (lambda (v) (set! n v)))) (define p (make 1)) "
                + "(define q (make 2)) ((second p) 7) (list ((first p)) ((first q)))", "(7 2)")]
    [InlineData("(define (f n) (define g (lambda () n)) (set! n (+ n 1)) (g)) (f 1)", "2")]
    // A default is evaluated in the call's scope, so what it defines is there with the parameters.
    [InlineData("(define (f a &optional (b (do (define c 3) c))) (list a b c)) (f 1)", "(1 3 3)")]
    [InlineData("(define (f a &optional (b (do (define c 3) c)) &key (d (+ c b))) (list a b c d)) (f 1)", "(1 3 3 6)")]
    public void ACallHasScopeOfItsOwn(string source, string expected) => Assert.Equal(expected, Run(source));

    [Theory]
    [InlineData("(let (x 1) (define y 2) (define z 3) (set! x 9) (list x y z))", "(9 2 3)")]
    [InlineData("(let (x 1) (define x 2) x)", "2")]
    [InlineData("(define (f) (let (x 1) (define y x) y)) (list (f) (f))", "(1 1)")]
    [InlineData("(let (x 1 f (lambda () x)) (set! x 2) (f))", "2")]
    // The body is in the scope of the last name, so a function bound there sees what the body defines.
    [InlineData("(let (x 1) (let (f (lambda () x)) (define x 5) (f)))", "5")]
    [InlineData("(let (x 1 g (lambda () (define x 8) x)) (list (g) x))", "(8 1)")]
    [InlineData("(define fs (list)) (dotimes (i 3) (let (j i) (set! fs (cons (lambda () j) fs)))) "
                + "(list ((first fs)) ((second fs)))", "(2 1)")]
    [InlineData("(defmacro def-two () `(do (define ,'one 1) (define ,'two 2))) (define (f) (def-two) (+ one two)) (f)", "3")]
    public void ALetHasScopesOfItsOwn(string source, string expected) => Assert.Equal(expected, Run(source));

    [Theory]
    // A name that a program defines after code has found the language's is the program's from then on.
    [InlineData("(define (use) (str 1 2)) (define a (use)) (define (str x y) :mine) (list a (use))",
        "(\"12\" :mine)")]
    [InlineData("(define (use) (str 1)) (define a (use)) (set! str (lambda (x) :mine)) (list a (use) (lisp/str 1))",
        "(\"1\" :mine \"1\")")]
    [InlineData("(define (use) count) (define a (use)) (define b 1) (define c 2) (define d 3) (define e 4) "
                + "(define g 5) (define h 6) (define i 7) (define j 8) (define count :mine) (list (use) b j)",
        "(:mine 1 8)")]
    [InlineData("(define b 1) (define c 2) (define d 3) (define e 4) (define g 5) (define h 6) (define i 7) "
                + "(define j 8) (define k 9) (define (use) (str 1)) (define a (use)) (define (str x) :mine) "
                + "(list a (use))", "(\"1\" :mine)")]
    [InlineData("(define (use) (str 1)) (define a (use)) (define (later) (define (str x) :local) (use)) "
                + "(list a (later) (use))", "(\"1\" \"1\" \"1\")")]
    public void TheNearestDefinitionOfANameIsTheOneFound(string source, string expected) =>
        Assert.Equal(expected, Run(source));

    [Fact]
    public void TheSameCodeFindsEachEvaluatorsOwnDefinitions()
    {
        using var other = new Evaluator();
        var code = Parser.ParseAll("(str 1)").Single();
        other.EvalAll("(define (str x) :theirs)");

        Assert.Equal("\"1\"", _evaluator.Eval(code).ToSyntax());
        Assert.Equal(":theirs", other.Eval(code).ToSyntax());
        Assert.Equal("\"1\"", _evaluator.Eval(code).ToSyntax());
    }

    [Fact]
    public void AssigningAParameterLeavesTheArrayACallerFromDotNetPassed()
    {
        var function = _evaluator.EvalAll("(define (f a) (set! a 2) a) f");
        SExprBase[] args = [new IntValue(1)];

        Assert.Equal("2", _evaluator.Call(function, args).ToSyntax());
        Assert.Equal("1", args[0].ToSyntax());
    }

    [Fact]
    public void AClosureKeepsItsArgumentsWhenACallerFromDotNetUsesTheArrayAgain()
    {
        var function = _evaluator.EvalAll("(define (f a) (lambda () a)) f");
        SExprBase[] args = [new IntValue(1)];
        var made = _evaluator.Call(function, args);
        args[0] = new IntValue(2);

        Assert.Equal("1", _evaluator.Call(made).ToSyntax());
    }

    // A scope with one name holds it apart from the arrays it moves to, which must not leave the first value reachable.
    [Theory]
    [InlineData(1)]
    [InlineData(7)] // the most names that arrays hold
    public void AScopeLetsGoOfAValueThatANameNoLongerHas(int others)
    {
        var scope = new Lispish.Environment();
        var first = DefineValue(scope, "a");
        for (var i = 0; i < others; i++) scope.Define($"n{i}", NilValue.Instance);
        scope.Define("a", NilValue.Instance);
        GC.Collect();

        Assert.False(first.IsAlive);
        GC.KeepAlive(scope);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DefineValue(Lispish.Environment scope, string name)
    {
        var value = new StringValue("first");
        scope.Define(name, value);
        return new WeakReference(value);
    }
}
