# Lispish

Lispish is a Lisp in the style of Clojure, running on .NET 11 (and .NET 10). It is an interpreter written in C#: you can use it from
a REPL or run `.lsp` files with it, and call .NET libraries directly.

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

After those, take whichever chapter you need from the list of pages. [Getting started](getting-started.md) says how to
run the examples and install Lispish.

## If you know Clojure

Forms have Clojure's shapes, with parentheses where Clojure has square brackets: `(let (x 1) x)`, not
`(let [x 1] x)`. The main differences to expect:

- Definitions use `define`, and anonymous functions use `lambda` or `=>`.
- There are no vector, map or set literals. Lists are the built-in collection, and .NET's collections are there for
  the rest.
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
