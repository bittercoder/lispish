# Lispish

Lispish is a Lisp in the style of Clojure, running on .NET 10. It is an interpreter written in C#: you can use it from
a REPL or run `.lsp` files with it, and call .NET libraries directly.

The examples on these pages run in your browser. Press **Run**, change the code, and run it again.

```lisp
(define (square x) (* x x))

(map square (list 1 2 3))
;=> (1 4 9)

(System.Console:WriteLine (System.String:Join ", " (list "a" "b" "c")))
;out> a, b, c
```

## Where to start

- [Getting started](getting-started.md): running the examples, and installing Lispish on your machine.
- [Values and literals](values.md): numbers, strings, keywords, lists, and what counts as true.
- [Functions and control flow](functions.md): defining functions, conditionals, loops and recursion.
- [Sequences](sequences.md): lists, lazy sequences, LINQ, sets and dictionaries.
- [Macros](macros.md): code that writes code, and new forms of your own.
- [Records, generics and protocols](records.md): your own data types, and functions that choose by type.
- [Errors and resources](errors.md): exceptions, your own exception types, and disposing of things.
- [.NET interop](dotnet.md): calling .NET, and what the browser cannot do.
- [Classes and interfaces](classes.md): your own .NET types, with `defclass`, `definterface` and `reify`.
- [Modules](modules.md): splitting a program into files with names of their own.
- [Async](async.md): `await`, tasks and async functions.
- [Browser limitations](browser.md): how running here differs from your own machine.
- [REPL](repl.md): a prompt in the browser for trying things.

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

## If you know C#

Code is written as lists, with the operator or function first: `(+ 1 2)` rather than `1 + 2`. A .NET static member is
written `Type:Member`, and an instance member is written `.Member` with the object as its first argument.

```lisp
(System.Math:Max 3 7)
;=> 7

(.ToUpper "lispish")
;=> "LISPISH"
```
