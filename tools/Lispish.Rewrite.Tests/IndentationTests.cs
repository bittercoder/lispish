using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class IndentationTests
{
    [Theory]
    [InlineData(
        "(define (f aaa\n           b)\n  b)",
        "(defn f [aaa\n         b]\n  b)")]
    [InlineData(
        "(define x (foo 1\n               2))",
        "(def x (foo 1\n            2))")]
    [InlineData(
        "(define x (let (a 1\n                b 2)\n            a))",
        "(def x (let [a 1\n             b 2]\n         a))")]
    [InlineData(
        "(define x (foo 1\n               ; why\n               (bar 2\n                    3)))",
        "(def x (foo 1\n            ; why\n            (bar 2\n                 3)))")]
    [InlineData("(f #(a\n     b))", "(f [a\n    b])")]
    [InlineData(
        "(map (lambda (x)\n       x)\n     xs)",
        "(map (fn [x]\n       x)\n     xs)")]
    [InlineData("(define x \"a\n           b\")", "(def x \"a\n           b\")")]
    [InlineData(
        "  (define (f x) \"Doc.\"\n    x)",
        "  (defn f\n    \"Doc.\"\n    [x]\n    x)")]
    [InlineData(
        "(define y (define (f x) \"Doc.\" x))",
        "(def y (defn f\n         \"Doc.\"\n         [x] x))")]
    public void MovesWhatWasAlignedWithWhatMoved(string before, string after) =>
        Assert.Equal(after, Rewriter.Rewrite(before).Text);
}
