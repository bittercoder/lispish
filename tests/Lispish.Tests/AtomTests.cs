using Lispish;

namespace Lispish.Tests;

/// <summary>immutable? says what is safe to share between processes, and an atom is a cell that holds one such value.</summary>
public class AtomTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Theory]
    [InlineData("(immutable? 1)", "true")]
    [InlineData("(immutable? 1.5)", "true")]
    [InlineData("(immutable? 1/2)", "true")]
    [InlineData("(immutable? 10000000000000000000000N)", "true")]
    [InlineData("(immutable? \"s\")", "true")]
    [InlineData("(immutable? :k)", "true")]
    [InlineData("(immutable? 'sym)", "true")]
    [InlineData("(immutable? #\\a)", "true")]
    [InlineData("(immutable? nil)", "true")]
    [InlineData("(immutable? true)", "true")]
    [InlineData("(immutable? (spawn (lambda () 1)))", "true")]
    [InlineData("(immutable? inc)", "true")]
    [InlineData("(immutable? '(1 2 (3)))", "true")]
    [InlineData("(immutable? '())", "true")]
    [InlineData("(immutable? #(1 #(2)))", "true")]
    [InlineData("(immutable? {:a #{1}})", "true")]
    [InlineData("(immutable? (atom 1))", "true")]
    [InlineData("(immutable? (do (defrecord pt (x y)) (pt 1 2)))", "true")]
    [InlineData("(immutable? (pair 1 2))", "false")]
    [InlineData("(immutable? (list (pair 1 2)))", "false")]
    [InlineData("(immutable? (mutable-dict))", "false")]
    [InlineData("(immutable? (mutable-set 1))", "false")]
    [InlineData("(immutable? (list 1 (mutable-dict)))", "false")]
    [InlineData("(immutable? (vector (mutable-dict)))", "false")]
    [InlineData("(immutable? (hash-map :a (mutable-set 1)))", "false")]
    [InlineData("(immutable? (set (mutable-dict)))", "false")]
    [InlineData("(immutable? (do (defrecord box (v)) (box (mutable-dict))))", "false")]
    [InlineData("(immutable? (lambda (x) x))", "true")] // made at the top level, so it holds only what is shared anyway
    [InlineData("(immutable? (let (n 1) (lambda (x) n)))", "false")]
    [InlineData("(immutable? (map inc '(1)))", "false")]
    [InlineData("(immutable? (new System.Text.StringBuilder))", "false")]
    public void ImmutableSaysWhatIsSafeToShare(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(deref (atom 1))", "1")]
    [InlineData("(atom? (atom 1))", "true")]
    [InlineData("(atom? 1)", "false")]
    [InlineData("(atom 1)", "#<atom 1>")]
    [InlineData("(let (a (atom 1)) (swap! a inc))", "2")]
    [InlineData("(let (a (atom 1)) (swap! a inc) (deref a))", "2")]
    [InlineData("(let (a (atom 1)) (swap! a + 10 20) (deref a))", "31")]
    [InlineData("(let (a (atom {})) (swap! a assoc :k 1) (get (deref a) :k))", "1")]
    [InlineData("(let (a (atom 1)) (reset! a 5))", "5")]
    [InlineData("(let (a (atom 1)) (reset! a 5) (deref a))", "5")]
    [InlineData("(let (a (atom 1)) (compare-and-set! a 1 2))", "true")]
    [InlineData("(let (a (atom 1)) (compare-and-set! a 9 2) (deref a))", "1")]
    [InlineData("(let (a (atom 1)) (compare-and-set! a 9 2))", "false")]
    [InlineData("(let (a (atom 0)) (swap! a (lambda (x) (if (equals x 0) (do (reset! a 100) 1) (+ x 1)))))", "101")] // a change in the middle makes swap! run the function again
    public void AnAtomHoldsAValueThatSwapChanges(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(atom)")]
    [InlineData("(deref 1)")]
    [InlineData("(swap! 1 inc)")]
    [InlineData("(reset! 1 2)")]
    [InlineData("(swap! (atom 1))")]
    public void AWrongCallIsAnError(string source) => Assert.Throws<EvalException>(() => Eval(source));
}
