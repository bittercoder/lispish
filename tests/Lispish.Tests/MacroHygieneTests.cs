using Lispish;

namespace Lispish.Tests;

/// <summary>A plain name in a template means what it means where the template is written, not where it ends up.</summary>
public class MacroHygieneTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private const string Pair = "(defmacro pair (a b) `(list ,a ,b)) ";

    [Theory]
    [InlineData(Pair + "(let (list '(1 2)) (pair 3 4))", "(3 4)")]
    [InlineData(Pair + "(define (f list) (pair list list)) (f 1)", "(1 1)")]
    // a name defined later is still found
    [InlineData("(defmacro m () `(helper)) (define (helper) 'ok) (let (helper 1) (m))", "ok")]
    // a macro made inside a function sees what was around it
    [InlineData("(define (make) (define y 10) (defmacro m () `y) (let (y 0) (m))) (make)", "10")]
    [InlineData("(let (y 10) (defmacro m () `(+ y 1)) (let (y 0) (m)))", "11")]
    // so does a template made by a function that the macro calls
    [InlineData("(define (wrap x) `(list ,x)) (defmacro m (x) (wrap x)) (let (list 0) (m 5))", "(5)")]
    // a fresh name captures nothing
    [InlineData("(defmacro or2 (a b) `(let (v# ,a) (if v# v# ,b))) (let (v 5) (or2 false v))", "5")]
    // and unquoting a quoted name captures on purpose
    [InlineData("(defmacro aif (test then) `(let (,'it ,test) (if ,'it ,then nil))) (aif 5 (+ it 1))", "6")]
    [InlineData("(defmacro m () `'(a b)) (m)", "(a b)")]
    [InlineData("(= `a 'a)", "true")]
    // a lambda written in a macro, or in a function, is part of it
    [InlineData("(define x 1) (defmacro m (x) `(do ,@(map (lambda (i) `(list x ,i)) (list 2)))) (m 99)", "(1 2)")]
    [InlineData("(define x 1) (define (h x) (first (map (lambda (i) `(list x ,i)) (list 2)))) (defmacro m () (h 99)) (m)", "(1 2)")]
    [InlineData("(define x 1) (defmacro m (x) (let (f (lambda () `x)) (f))) (m 99)", "1")]
    // but a macro made by a function still sees what that function could
    [InlineData("(define (make y) (defmacro m () (first (map (lambda (i) `y) (list 1)))) (m)) (define y 0) (make 7)", "7")]
    public void KeepsTheMeaningOfNames(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(let (x 1) 2)", "x")]
    [InlineData("(lambda (x) 2)", "x")]
    [InlineData("(define x 2)", "x")]
    [InlineData("(define (x) 2)", "x")]
    [InlineData("(define (,'f x) 2)", "x")]
    [InlineData("(defmacro x () 2)", "x")]
    [InlineData("(defmacro ,'f ((x)) 2)", "x")]
    public void ATemplateCannotBindAPlainName(string template, string name) => Assert.StartsWith(
        $"Cannot bind {name}, which is written in a template: use {name}# for a fresh name, or ,'{name} to mean it",
        Assert.Throws<EvalException>(() => Eval($"(defmacro m () `{template}) (m)")).Detail);

    [Theory]
    // a method goes on the generic function the template means, not one of the same name where the macro is used
    [InlineData("(defgeneric area (s)) (defrecord sq (a)) (defmacro m () `(defmethod area ((s# sq)) 1)) (let () (defgeneric area (s)) (m)) (area (sq 2))", "1")]
    // and its types are the template's
    [InlineData("(defrecord sq (a)) (defgeneric area (s)) (defmacro m () `(defmethod area ((s# sq)) 1)) (define old (sq 2)) (let () (defrecord sq (a)) (m)) (area old)", "1")]
    // as are the short names of .NET types
    [InlineData("(import System.Math :as M) (defmacro m () `(M:Abs -1)) (let () (import System.String :as M) (m))", "1")]
    [InlineData("(import System.Text.StringBuilder :as B) (defmacro m () `(.ToString (new B \"a\"))) (let () (import System.Uri :as B) (m))", "\"a\"")]
    public void ADefinitionUsesWhatTheTemplateMeans(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(defrecord pt (x))", "pt")]
    [InlineData("(defgeneric g (a))", "g")]
    [InlineData("(defprotocol p (g (a)))", "p")]
    [InlineData("(defprotocol ,'p (g (a)))", "g")]
    public void NorCanARecordGenericOrProtocolBeNamed(string template, string name) => Assert.StartsWith(
        $"Cannot bind {name},",
        Assert.Throws<EvalException>(() => Eval($"(defmacro m () `{template}) (m)")).Detail);

    [Fact]
    public void NorCanAMethod() => Assert.StartsWith(
        "Cannot bind s,",
        Assert.Throws<EvalException>(() => Eval(
            "(defgeneric g (s)) (defmacro m () `(defmethod g (s) 1)) (m)")).Detail);
}
