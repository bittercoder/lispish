using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class ReifyTests
{
    [Fact]
    public void MethodsSeeTheVariablesAroundThem() =>
        Assert.Equal("(1 -1)", Eval("""
            (define (ordering sign)
              (reify (:implements System.Collections.Generic.IComparer<int>
                       (Compare (this a b) (* sign (- a b))))))
            (define up (ordering 1))
            (define down (ordering -1))
            (list (.Compare up 2 1) (.Compare down 2 1))
            """));

    [Fact]
    public void OneClassServesEveryEvaluationOfAForm() =>
        Assert.Equal("true", Eval("""
            (define (make) (reify (:implements System.IDisposable (Dispose (this) nil))))
            (equals (.GetType (make)) (.GetType (make)))
            """));

    [Fact]
    public void SeveralInterfacesAndMethodsOfItsOwn() =>
        Assert.Equal("(\"peek\" 3)", Eval("""
            (define word "peek")
            (define x (reify
              (:implements System.IDisposable (Dispose (this) nil))
              (:implements System.ICloneable (Clone (this) 3))
              (method Peek (this) string word)))
            (.Dispose x)
            (list (.Peek x) (.Clone x))
            """));

    [Fact]
    public void ABaseClassCanBeGivenArguments() =>
        Assert.Equal("(\"bad\" \"worse\")", Eval("""
            (define extra "worse")
            (define e (reify (:extends System.Exception
                               (:args "bad")
                               (property Source (get (this) extra) (set (this v) nil)))))
            (list (.Message e) (.Source e))
            """));

    [Theory]
    [InlineData("(reify (:implements System.IDisposable))", "reify: Reified does not implement System.IDisposable.Dispose")]
    [InlineData("(reify (static A () int 1))", "reify: unknown member (static A () int 1)")]
    public void Mistakes(string source, string message) => Fails(message, source);
}
