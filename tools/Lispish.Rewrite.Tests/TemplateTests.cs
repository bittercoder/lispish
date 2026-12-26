using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class TemplateTests
{
    [Theory]
    [InlineData("'(define x (lambda (a) a))", "'(define x (lambda (a) a))")]
    [InlineData("(quote (let (a 1) a))", "(quote (let (a 1) a))")]
    [InlineData("(eval '(define (f) 1))", "(eval '(defn f [] 1))")]
    [InlineData("(macroexpand-1 '(when-let (a 1) a))", "(macroexpand-1 '(when-let [a 1] a))")]
    [InlineData("`(define ,name ,v)", "`(def ~name ~v)")]
    [InlineData("`(define (,name ,@params) ,@body)", "`(defn ~name [~@params] ~@body)")]
    [InlineData("`(let (,x 1 ,@more) ',(lambda (a) a))", "`(let [~x 1 ~@more] '~(fn [a] a))")]
    public void RewritesCodeButNotData(string before, string after) => Assert.Equal(after, Rewriter.Rewrite(before).Text);

    [Theory]
    [InlineData("'(define x 1)", "quoted")]
    [InlineData("`(lambda ,params x)", "not written out")]
    [InlineData("`(let ,bindings x)", "not written out")]
    [InlineData("(map => xs)", "old name")]
    [InlineData("(define (f fn) (fn 1))", "new name")]
    [InlineData("(define-async x 1)", "not a function")]
    [InlineData("(define ~x [a] @b)", "now means something")]
    [InlineData("(declare (shape ((:name x) (:outside c)) & body))", "shape")]
    [InlineData("(list 'lambda args body)", "quoted")]
    [InlineData("; use (define x 1)\n1", "comment")]
    [InlineData("(f \"as in (lambda (x) x)\")", "string")]
    [InlineData("(module lispish.common-lisp (export a)) (defmacro a (x) x)", "Common Lisp input")]
    public void ReportsWhatItIsUnsureOf(string code, string about) =>
        Assert.Contains(Rewriter.Rewrite(code).Notes, note => note.Message.Contains(about));

    [Fact]
    public void ReportsNothingForPlainCode() =>
        Assert.Empty(Rewriter.Rewrite("(define (f a) (let (b a) `(c ,b)))").Notes);
}
