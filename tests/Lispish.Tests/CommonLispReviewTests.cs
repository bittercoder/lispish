using Lispish;

namespace Lispish.Tests;

/// <summary>Findings from review of the lispish.common-lisp module.</summary>
public class CommonLispReviewTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static string Cl(string source, string names) => Eval($"(require lispish.common-lisp :refer ({names}))\n{source}");

    [Fact]
    public void DotimesEvaluatesItsCountOnceWithAResultForm() =>
        Assert.Equal("(1 3)", Cl("(define n 0) (define (next) (set! n (+ n 1)) 3) (define r (dotimes (i (next) i) nil)) (list n r)", "dotimes"));

    [Fact]
    public void DefaultInitargsAreOnlyEvaluatedWhenTheKeyIsMissing() =>
        Assert.Equal("(1 9)", Cl("""
            (define n 0)
            (defclass a () ((x :initarg :x :accessor ax)) (:default-initargs :x (do (set! n (+ n 1)) 9)))
            (make-instance 'a :x 1)
            (define o (make-instance 'a))
            (list n (slot-value o 'x))
            """, "defclass make-instance slot-value"));

    [Fact]
    public void DefaultInitargsOfAnAncestorAreNotEvaluatedWhenOverridden() =>
        Assert.Equal("0", Cl("""
            (define n 0)
            (defclass a () ((x :initarg :x :accessor ax)) (:default-initargs :x (do (set! n (+ n 1)) 9)))
            (defclass b (a) () (:default-initargs :x 2))
            (make-instance 'b)
            n
            """, "defclass make-instance"));

    [Fact]
    public void ARedefinedCoreNameIsNotReplacedByRequire() =>
        Assert.Throws<EvalException>(() => Cl("(define (cdr x) 1)\n(require lispish.common-lisp :refer (cdr))", "t"));

    // typep is a macro, so it cannot be a value; cl-typep is the function it expands to.
    [Fact]
    public void ClTypepIsAFunctionUsableAsAValue() =>
        Assert.Equal("(true false)", Cl("(list (apply cl-typep (list 1 'integer)) (first (map (lambda (x) (cl-typep x 'string)) '(1))))", "cl-typep"));

    [Fact]
    public void DefmethodReferredByNameStillExtendsACoreGeneric() =>
        Assert.Equal("true", Cl("(defmethod number? ((x keyword)) true) (number? :a)", "defmethod"));

    [Fact]
    public void ConsOntoADictionaryIsNotAPair() =>
        Assert.Equal("false", Cl("(pair? (cons 1 (mutable-dict)))", "cons"));
}
