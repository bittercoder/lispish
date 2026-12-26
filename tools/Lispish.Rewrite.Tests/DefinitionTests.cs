using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class DefinitionTests
{
    [Theory]
    [InlineData("(define x 1)", "(def x 1)")]
    [InlineData("(define (f a b) (+ a b))", "(defn f [a b] (+ a b))")]
    [InlineData("(define (f) 1)", "(defn f [] 1)")]
    [InlineData("(define (f & more) more)", "(defn f [& more] more)")]
    [InlineData("(define (f a &optional (b 1)) b)", "(defn f [a &optional (b 1)] b)")]
    [InlineData("(define-async (f a) (await a))", "(defn-async f [a] (await a))")]
    [InlineData("(lambda (a) a)", "(fn [a] a)")]
    [InlineData("(lambda () 1)", "(fn [] 1)")]
    [InlineData("(async-lambda (a) a)", "(fn-async [a] a)")]
    [InlineData("(=> x (* x 2))", "(fn [x] (* x 2))")]
    [InlineData("(=> (a b) (* a b))", "(fn [a b] (* a b))")]
    [InlineData("(lisp/define x (lisp/lambda (a) a))", "(lisp/def x (lisp/fn [a] a))")]
    [InlineData("(map (lambda (x) (define y x)) xs)", "(map (fn [x] (def y x)) xs)")]
    [InlineData("(define (f a) \"Adds.\" a)", "(defn f\n  \"Adds.\"\n  [a] a)")]
    [InlineData("(define (f a) \"just a string\")", "(defn f [a] \"just a string\")")]
    [InlineData("(define (f a)\n  \"Adds\n  one.\"\n  (+ a 1))", "(defn f\n  \"Adds\n  one.\"\n  [a]\n  (+ a 1))")]
    [InlineData("  (define (f a) ; note\n    \"Doc.\"\n    a)", "  (defn f\n    \"Doc.\"\n    [a] ; note\n    a)")]
    [InlineData("(define (f a) ; why\n  a)", "(defn f [a] ; why\n  a)")]
    public void RewritesDefinitions(string before, string after) => Assert.Equal(after, Rewriter.Rewrite(before).Text);
}
