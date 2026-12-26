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
    [InlineData("(defn f [a] (set! a (+ a 1)) a) (def x 1) (list (f x) x)", "(2 1)")]
    // Each call has names of its own, whatever another call of the function defined.
    [InlineData("(defn f [a] (when a (def b 2)) (if a b :none)) (list (f true) (f false))", "(2 :none)")]
    [InlineData("(def b 0) (defn f [a] (when a (def b 2)) b) (list (f true) (f false) b)", "(2 0 0)")]
    [InlineData("(defn f [a] (def b (+ a 1)) (def c (+ b 1)) (list a b c)) (list (f 1) (f 5))",
        "((1 2 3) (5 6 7))")]
    [InlineData("(defn f [a] (def a 9) a) (list (f 1) (f 2))", "(9 9)")]
    [InlineData("(defn f [a b c d] (def e 5) (def g 6) (def h 7) (def i 8) (def j 9) (def k 10) "
                + "(set! a 0) (list a b c d e g h i j k)) (list (f 1 2 3 4))", "((0 2 3 4 5 6 7 8 9 10))")]
    [InlineData("(defn f [a b c d e g h i j] (set! j (+ j a)) (list a j)) (f 1 2 3 4 5 6 7 8 9)", "(1 10)")]
    [InlineData("(defn make [n] (list (fn [] n) (fn [v] (set! n v)))) (def p (make 1)) "
                + "(def q (make 2)) ((second p) 7) (list ((first p)) ((first q)))", "(7 2)")]
    [InlineData("(defn f [n] (def g (fn [] n)) (set! n (+ n 1)) (g)) (f 1)", "2")]
    // A default is evaluated in the call's scope, so what it defines is there with the parameters.
    [InlineData("(defn f [a &optional (b (do (def c 3) c))] (list a b c)) (f 1)", "(1 3 3)")]
    [InlineData("(defn f [a &optional (b (do (def c 3) c)) &key (d (+ c b))] (list a b c d)) (f 1)", "(1 3 3 6)")]
    public void ACallHasScopeOfItsOwn(string source, string expected) => Assert.Equal(expected, Run(source));

    [Theory]
    [InlineData("(let [x 1] (def y 2) (def z 3) (set! x 9) (list x y z))", "(9 2 3)")]
    [InlineData("(let [x 1] (def x 2) x)", "2")]
    [InlineData("(defn f [] (let [x 1] (def y x) y)) (list (f) (f))", "(1 1)")]
    [InlineData("(let [x 1 f (fn [] x)] (set! x 2) (f))", "2")]
    // The body is in the scope of the last name, so a function bound there sees what the body defines.
    [InlineData("(let [x 1] (let [f (fn [] x)] (def x 5) (f)))", "5")]
    [InlineData("(let [x 1 g (fn [] (def x 8) x)] (list (g) x))", "(8 1)")]
    [InlineData("(def fs (list)) (dotimes [i 3] (let [j i] (set! fs (cons (fn [] j) fs)))) "
                + "(list ((first fs)) ((second fs)))", "(2 1)")]
    [InlineData("(defmacro def-two [] `(do (def ~'one 1) (def ~'two 2))) (defn f [] (def-two) (+ one two)) (f)", "3")]
    public void ALetHasScopesOfItsOwn(string source, string expected) => Assert.Equal(expected, Run(source));

    [Theory]
    // A name that a program defines after code has found the language's is the program's from then on.
    [InlineData("(defn use [] (str 1 2)) (def a (use)) (defn str [x y] :mine) (list a (use))",
        "(\"12\" :mine)")]
    [InlineData("(defn use [] (str 1)) (def a (use)) (set! str (fn [x] :mine)) (list a (use) (lisp/str 1))",
        "(\"1\" :mine \"1\")")]
    [InlineData("(defn use [] count) (def a (use)) (def b 1) (def c 2) (def d 3) (def e 4) "
                + "(def g 5) (def h 6) (def i 7) (def j 8) (def count :mine) (list (use) b j)",
        "(:mine 1 8)")]
    [InlineData("(def b 1) (def c 2) (def d 3) (def e 4) (def g 5) (def h 6) (def i 7) "
                + "(def j 8) (def k 9) (defn use [] (str 1)) (def a (use)) (defn str [x] :mine) "
                + "(list a (use))", "(\"1\" :mine)")]
    [InlineData("(defn use [] (str 1)) (def a (use)) (defn later [] (defn str [x] :local) (use)) "
                + "(list a (later) (use))", "(\"1\" \"1\" \"1\")")]
    public void TheNearestDefinitionOfANameIsTheOneFound(string source, string expected) =>
        Assert.Equal(expected, Run(source));

    [Fact]
    public void TheSameCodeFindsEachEvaluatorsOwnDefinitions()
    {
        using var other = new Evaluator();
        var code = Parser.ParseAll("(str 1)").Single();
        other.EvalAll("(defn str [x] :theirs)");

        Assert.Equal("\"1\"", _evaluator.Eval(code).ToSyntax());
        Assert.Equal(":theirs", other.Eval(code).ToSyntax());
        Assert.Equal("\"1\"", _evaluator.Eval(code).ToSyntax());
    }

    [Fact]
    public void AssigningAParameterLeavesTheArrayACallerFromDotNetPassed()
    {
        var function = _evaluator.EvalAll("(defn f [a] (set! a 2) a) f");
        SExprBase[] args = [new IntValue(1)];

        Assert.Equal("2", _evaluator.Call(function, args).ToSyntax());
        Assert.Equal("1", args[0].ToSyntax());
    }

    [Fact]
    public void AClosureKeepsItsArgumentsWhenACallerFromDotNetUsesTheArrayAgain()
    {
        var function = _evaluator.EvalAll("(defn f [a] (fn [] a)) f");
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
