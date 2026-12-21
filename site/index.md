# Lispish

Lispish is an indulgent, Lisp-derived language on the .NET runtime. It is for the project that is yours alone: macros, actors,
error messages that teach, a great deal of syntactic sugar, and all of the .NET libraries a call away. For work that others
must maintain, use C#. It runs on .NET 11 (and .NET 10), from a REPL or as `.lsp` files.

The examples on these pages run in your browser. Change the code and watch the result change.

```lisp
(define (square x) (* x x))

(map square (list 1 2 3))
;=> (1 4 9)

(System.Console:WriteLine (System.String:Join ", " (list "a" "b" "c")))
;out> a, b, c
```

## Where to start

New to Lisp? Read these in order. They assume that you know C#, and nothing about Lisp.

1. [S-expressions](s-expressions.md): the syntax, all of it.
2. [Forms and evaluation](forms.md): how code is run.
3. [Defining names](names.md), [Functions](functions.md) and [Quoting](quoting.md).

After those, take whichever chapter you need from the contents in the sidebar. [Getting started](getting-started.md) says how to
run the examples and install Lispish.
There are also guides to [serving web APIs](web.md), [formatting code](formatter.md), [Parinfer](parinfer.md) and [setting up an editor](editor-setup.md).

## If you know Clojure

Forms have Clojure's shapes, with parentheses where Clojure has square brackets: `(let (x 1) x)`, not
`(let [x 1] x)`. The main differences to expect:

- Definitions use `define`, and anonymous functions use `lambda` or `=>`.
- Vectors, maps and sets have literals: `#(1 2 3)`, `{:a 1}` and `#{1 2}`. As in Clojure they never change and their
  items are evaluated, but a vector is written with `#(` and not `[`. Changeable .NET collections are `mutable-dict`
  and `mutable-set`.
- Numbers, strings and characters are .NET values, and `#\a` is how a character is written.

```lisp
(define (add-tax price) (* price 1.15M))
(map add-tax (list 10 20))
;=> (11.50M 23.00M)

(map (=> x (+ x 1)) (list 1 2 3))
;=> (2 3 4)
```

## Coming from C#

Code is written as lists, with the operator or function first: `(+ 1 2)` rather than `1 + 2`. A .NET static member is
written `Type:Member`, and an instance member is written `.Member` with the object as its first argument.

```lisp
(System.Math:Max 3 7)
;=> 7

(.ToUpper "lispish")
;=> "LISPISH"
```

| C# | Lispish |
| --- | --- |
| `Math.Max(a, b)` | `(System.Math:Max a b)` |
| `text.ToUpper()` | `(.ToUpper text)` |
| `new StringBuilder()` | `(new System.Text.StringBuilder)` |
| `var x = 1;` | `(define x 1)` |
| `x => x * 2` | `(=> x (* x 2))` |
| `test ? a : b` | `(if test a b)` |
| `$"Hello {name}"` | `($ "Hello {name}")` |

The [reference](reference/index.md) lists every name the language has, with how a call is written, what it does, its definition
and, for a macro, what a call of it expands to.
