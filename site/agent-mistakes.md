# Common mistakes

These are habits from other languages that Lispish rejects, each with what to write. `lispish check` reports most of
them.

## Definitions

A parameter with no type is reported as soon as it's used in a way that needs one:

```lisp no-run
(defn double [x] (* x 2))                                ; error: the type of x is unknown
(defn double [(x :type Number)] :returns Number (* x 2)) ; right
```

A function has one list of parameters. Use `&optional` or `&` in place of several
[arities](functions.md):

```lisp no-run
(defn add ([x] (add x 1)) ([x y] (+ x y)))                              ; error
(defn add [(x :type Number) &optional (y 1 :type Number)] (+ x y))      ; right
```

Other definitions that differ:

| Don't write | Write |
|---|---|
| `(def limit "The most." 10)` | `(def limit 10)`, with a comment. `def` has no docstring |
| `(define (f x) x)` or `(defun f (x) x)` | `(defn f [x] x)` |
| `(let ((x 1)) x)` | `(let [x 1] x)` |
| `(letfn [(f [] 1)] (f))` | a `defn`, or `let` with `fn` |
| `(defmulti area :shape)` | [`defgeneric`](generics.md), which chooses by type, or a [union](unions.md) and `match` |
| `(->book "Dune")` | `(book "Dune")` |

## Names that don't exist

| Don't write | Write |
|---|---|
| `(ns app.core ...)` | `(module app.core (export ...))` and `(require name :as a)` |
| `(str/join ", " xs)` | `(join ", " xs)` |
| `(ref 0)`, `alter` | `(tref 0)`, and `swap!` inside `dosync` |
| `(ex-info "bad" {})` | `(raise-error "bad")`, or [`defexception`](exceptions.md) |
| `(comment ...)`, `#_` | `;`, or `#|` and `|#` around a block |

There's also no `into`, `merge`, `update`, `get-in`, `assoc-in`, `group-by`, `frequencies`, `map-indexed`, `reduce-kv`
or `some->`. Search before you use a name that you haven't seen in Lispish: `lispish doc --search <word>`.

## .NET and errors

| Don't write | Write |
|---|---|
| `(Math/max 1 2)` | `(System.Math:Max 1 2)`. `/` is for module aliases |
| `(StringBuilder.)` | `(new System.Text.StringBuilder)` |
| `(.. "a" ToUpper)` | `(-> "a" (.ToUpper))` |
| `(throw "boom")` | `(raise-error "boom")`, or throw an exception object |

`format` is .NET's, with `{0}`. For `%d` and `%s` there's [`cj-format`](format.md).
