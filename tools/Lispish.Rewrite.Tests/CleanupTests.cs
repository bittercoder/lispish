using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class CleanupTests
{
    // 8: every form that the table rewrites is noticed where it is left.
    [Theory]
    [InlineData("""x = "see (defclass C x)";""")]
    [InlineData("""x = "see (defprotocol P x)";""")]
    [InlineData("""x = "see (for-range (i 0 1))";""")]
    public void NoticesEveryFormOfTheTable(string code) => Assert.NotEmpty(CSharpFile.Rewrite(code).Notes);

    [Theory]
    [InlineData("see (match x y)")]
    [InlineData("see (fn [x] x)")]
    public void SaysNothingOfFormsThatAreWrittenAsBefore(string comment) =>
        Assert.Empty(Rewriter.Rewrite("; " + comment).Notes);

    // 10: a comma is an unquote only inside a backquote.
    [Theory]
    [InlineData("(f a, b)", "(f a, b)")]
    [InlineData("`(a ,b)", "`(a ~b)")]
    [InlineData("(quasiquote (a ,b))", "(quasiquote (a ~b))")]
    [InlineData("`(a `(b ,,c))", "`(a `(b ~~c))")]
    [InlineData("`(a ,(f x, y))", "`(a ~(f x, y))")]
    [InlineData("(define x 1) (a ,b)", "(def x 1) (a ,b)")]
    public void RewritesCommasOnlyInABackquote(string before, string after) =>
        Assert.Equal(after, Rewriter.Rewrite(before).Text);

    [Theory]
    [InlineData("(f a, b)")]
    [InlineData("'(a ,@b)")]
    public void NotesTheCommasItLeaves(string code) =>
        Assert.Contains(Rewriter.Rewrite(code).Notes, n => n.Kind == NoteKind.BareComma);

    [Fact]
    public void LeavesCommasOutsideABackquoteInPagesToo() =>
        Assert.Equal("```lisp\n(def x ,y)\n```\n", MarkdownFile.Rewrite("```lisp\n(define x ,y)\n```\n").Text);

    // 12: Common Lisp mode keeps only what the module redefines.
    [Fact]
    public void RewritesLispishFormsInCommonLispMode()
    {
        const string require = "(require lispish.common-lisp)\n";
        Assert.Equal(
            require + "(defrecord r [a])\n(when-let [a 1] (match a b (let ((c b)) c)))\n"
            + "(defmethod g ((x list)) x)\n(dotimes (i 2) (doseq [x i] x))\n(defclass c () ((a)))",
            Rewriter.Rewrite(
                require + "(defrecord r (a))\n(when-let (a 1) (match a b (let ((c b)) c)))\n"
                + "(defmethod g ((x list)) x)\n(dotimes (i 2) (doseq (x i) x))\n(defclass c () ((a)))").Text);
    }
}
