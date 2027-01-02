# Upgrading from 0.5 or 0.6

A program written for Lispish 0.5 or 0.6 needs these changes. Make them after you run
[`lispish upgrade`](upgrading.md), along with the later changes on that page.

## From 0.6

Lispish 0.7.0 reports mistakes in options that 0.6 ignored:

- A misspelled option of `forward`, `flow/graph`, `flow/->mermaid`, `flow/->dot` or `flow/->svg` is an error.
- An option written twice is an error for [supervisors](supervisors.md) and the flow functions too.

```lisp
(flow/graph "shop" :docs "Takes orders")
;error> flow/graph: unknown keyword :docs
```

The messages for unknown, missing and repeated options changed, for example to `unknown keyword :sep`. Change tests
that compare the old text.

## From 0.5

Lispish 0.6 changed how code is written, to be much as Clojure is. The old forms, lists of names and literals are
errors that say what to write. Your editor offers to rewrite most of them.

```lisp
(language :types :loose)   ; the old form is what this shows
(define (add a b) (+ a b))
;error> define: write defn instead
```

| Before | Now |
| --- | --- |
| `define` | [`def` and `defn`](functions.md) |
| `define-async` | `defn-async` |
| `lambda`, `=>` | [`fn`](lambdas.md) |
| `async-lambda` | `fn-async` |
| `(let (x 1) x)`, and other lists of names | `(let [x 1] x)` |
| `#(1 2)` | `[1 2]` |
| `#\a` | `\a` |
| `,x` and `,@xs` | `~x` and `~@xs` |

An old literal, such as `#\a`, stops the reading of its file. Run `lispish check` again after you fix one.

It can't find three changes, so look for them yourself:

- A comma is whitespace, so `` `(f ,x) `` now holds the name `x`. No error is reported for the template.
- `#(...)` is a [short function](lambdas.md#short-functions). One that was a vector may still read as a function.
- Vectors print as `[1 2 3]` and characters as `\a`. Change code and tests that compare printed values.

A [library](libraries.md) package that holds modules and was made for a Lispish before 0.6 doesn't load. Its author has
to [upgrade it](making-libraries.md), rewrite what `lispish check` shows and pack it again.
