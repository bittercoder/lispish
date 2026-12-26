using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class MarkdownTests
{
    [Theory]
    [InlineData("a\n```lisp\n(define x 1)\n```\n", "a\n```lisp\n(def x 1)\n```\n")]
    [InlineData("- a\n\n  ```lisp\n  (define (f a) \"Doc.\"\n    a)\n  ```\n", "- a\n\n  ```lisp\n  (defn f\n    \"Doc.\"\n    [a]\n    a)\n  ```\n")]
    [InlineData("```compare clojure\n(define a 1)\n---\n(define b 2)\n===\n#(1)\n---\n#(2)\n```\n",
        "```compare clojure\n(define a 1)\n---\n(def b 2)\n===\n#(1)\n---\n[2]\n```\n")]
    [InlineData("```repl\nlispish> (define x #(1))\nx\nlispish> (let (a x)\n  a)\n#(1)\n```\n",
        "```repl\nlispish> (def x [1])\nx\nlispish> (let [a x]\n  a)\n#(1)\n```\n")]
    [InlineData("```csharp\nEval(\"(define x 1)\");\n```\n", "```csharp\nEval(\"(def x 1)\");\n```\n")]
    [InlineData("```sh\nlispish -e '(define x 1)'\n```\n", "```sh\nlispish -e '(define x 1)'\n```\n")]
    [InlineData("Use `(define x 1)`.\n", "Use `(define x 1)`.\n")]
    [InlineData("```lisp\n(require lispish.common-lisp)\n(let ((a 1)) `,a)\n```\n", "```lisp\n(require lispish.common-lisp)\n(let ((a 1)) `,a)\n```\n")]
    public void RewritesCodeBlocks(string before, string after) => Assert.Equal(after, MarkdownFile.Rewrite(before).Text);

    [Theory]
    [InlineData("Use `(define x 1)`.\n", "inline code")]
    [InlineData("A `lambda` is\n", "inline code")]
    [InlineData("A `(f a\n#(b))` span\n", "inline code")]
    [InlineData("```text\n(define x 1)\n```\n", "text block")]
    [InlineData("```repl\nlispish> 1\n#(1)\n```\n", "repl output")]
    [InlineData("```lisp\n(require lispish.common-lisp)\n```\n```lisp\n(let ((a 1)) a)\n```\n", "Common Lisp")]
    public void ReportsWhatItLeaves(string text, string about)
    {
        var result = MarkdownFile.Rewrite(text);
        Assert.Contains(result.Notes, note => note.Message.Contains(about));
    }
}
