# Lispish for Clojure developers

Lispish is not Clojure, but it is close enough that you will read most of it without help. These four pages list what
differs, so that you can skip what you know: this one is the syntax, then [data](clojure-data.md),
[abstractions](clojure-abstractions.md) and [.NET](clojure-dotnet.md).

## Brackets

Forms have Clojure's shapes, with parentheses where Clojure has square brackets: `(let (x 1) x)`, not `(let [x 1] x)`.
Square brackets are not used at all. A vector is written `#(1 2 3)`.

```compare clojure
(let [x 1
      y 2]
  (+ x y))
---
(let (x 1
      y 2)
  (+ x y))
===
[1 2 3]
---
#(1 2 3)
===
(defn add [a b] (+ a b))
---
(define (add a b) (+ a b))
===
(fn [x] (* x 2))
---
(=> x (* x 2))
```

## Defining things

There is no `def`, `defn` or `fn`. Definitions use `define`, and anonymous functions use `lambda`, or `=>` for a short one.

```lisp
(define pi 3.14)
(define (area r) (* pi r r))

(map (=> r (area r)) (list 1 2))
;=> (3.14 12.56)
```

## No `recur`

There is no `loop` and no `recur`. A function that calls itself in tail position takes no stack, so a loop is written as
that. [Loops and recursion](recursion.md) has the details.

## Quoting

A backquote template uses `,x` and `,@xs` where Clojure uses `~x` and `~@xs`. There is no auto-qualifying of symbols, and
[templates](templates.md) says how a macro keeps its own names from clashing with the caller's.

```compare clojure
`(+ 1 ~n ~@more)
---
`(+ 1 ,n ,@more)
```

## True, false and nil

As in Clojure only `false` and `nil` are false. `nil` is .NET's `null`, and is not the empty list. See
[True, false, nil and equality](truth.md).

## Characters and strings

Strings and characters are .NET's, and a character is written `#\a`. See [Strings and characters](characters.md).
