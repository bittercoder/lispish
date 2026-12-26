using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class LexicalTests
{
    [Theory]
    [InlineData("#(1 #(2))", "[1 [2]]")]
    [InlineData("'#(a b)", "'[a b]")]
    [InlineData("(match v #(a b) a)", "(match v [a b] a)")]
    [InlineData("`(a ,b ,@c)", "`(a ~b ~@c)")]
    [InlineData("(list #\\a #\\( #\\space #\\,)", "(list \\a \\( \\space \\,)")]
    [InlineData("(f Dictionary<String,Int32> System.Byte[])", "(f Dictionary<String,Int32> System.Byte[])")]
    [InlineData("(get m k) (deref a) ; #(,x)\n\"#(,x)\"", "(get m k) (deref a) ; #(,x)\n\"#(,x)\"")]
    [InlineData("(f(lambda() 1))", "(f(fn [] 1))")]
    [InlineData("(define(f a)a)", "(defn f [a]a)")]
    public void RewritesReaderSyntax(string before, string after) => Assert.Equal(after, Rewriter.Rewrite(before).Text);

    private const string Everything = "(define (f a) (let (x #(#\\a)) `,x))";

    [Theory]
    [InlineData("Defs", "(defn f (a) (let (x #(#\\a)) `,x))")]
    [InlineData("Params", "(define (f a) (let (x #(#\\a)) `,x))")]
    [InlineData("Defs,Params", "(defn f [a] (let (x #(#\\a)) `,x))")]
    [InlineData("Bindings", "(define (f a) (let [x #(#\\a)] `,x))")]
    [InlineData("Vectors", "(define (f a) (let (x [#\\a]) `,x))")]
    [InlineData("Unquote", "(define (f a) (let (x #(#\\a)) `~x))")]
    [InlineData("Chars", "(define (f a) (let (x #(\\a)) `,x))")]
    public void RewritesOnlyWhatIsAsked(string only, string after)
    {
        var categories = only.Split(',').Select(Enum.Parse<Category>).ToHashSet();
        Assert.Equal(after, Rewriter.Rewrite(Everything, new Options(categories)).Text);
    }

    [Theory]
    [InlineData("(require lispish.common-lisp :refer (defun let))\n(define (f a) (let ((b a)) `,b #(#\\a)))",
        "(require lispish.common-lisp :refer (defun let))\n(defn f [a] (let ((b a)) `,b #(#\\a)))")]
    [InlineData("(require lispish.common-lisp)\n(defun f (x) (mapcar (lambda (y) y) x))\n(map (=> y y) (async-lambda (z) z))",
        "(require lispish.common-lisp)\n(defun f (x) (mapcar (lambda (y) y) x))\n(map (fn [y] y) (fn-async [z] z))")]
    public void LeavesCommonLispButForLispishForms(string before, string after) =>
        Assert.Equal(after, Rewriter.Rewrite(before).Text);
}
