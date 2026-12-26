# Lispish for Clojure developers

Lispish code looks much like Clojure, but it isn't Clojure. This page lists the differences in syntax. Three more pages
cover [data](clojure-data.md), [abstractions](clojure-abstractions.md) and [.NET and concurrency](clojure-dotnet.md).

```compare clojure
(let [x 1
      y 2]
  (+ x y))
---
(let (x 1
      y 2)
  (+ x y))
```

## Brackets

Forms have Clojure's shapes, with parentheses where Clojure has square brackets. Square brackets aren't part of the
syntax.

A vector is written `#(1 2 3)`. That isn't an anonymous function, as it is in Clojure.

```compare clojure
[1 2 3]
---
#(1 2 3)
===
#(* % 2)
---
(=> x (* x 2))
```

## Definitions

There's no `def`, `defn` or `fn`. Use `define` to name a value or a function. Anonymous functions are `lambda`, or `=>`
for a short one.

```compare clojure
(def pi 3.14)
(defn add [a b] (+ a b))
(fn [x] (* x 2))
---
(define pi 3.14)
(define (add a b) (+ a b))
(lambda (x) (* x 2))
```

`let` and parameter lists don't destructure. Use [`match`](pattern-matching.md) to take a value apart.

## Loops

There's no `loop` and no `recur`. A function that calls itself in tail position takes no stack, so you write a loop as a
function. So do two functions that call each other. [Loops and recursion](recursion.md) says which calls are in tail
position.

```lisp
(define (count-down n)
  (if (= n 0)
      :done
      (count-down (- n 1))))

(count-down 100000)
;=> :done
```

## Looking things up

Keywords, maps, sets and vectors are [functions](keywords.md#looking-things-up), as in Clojure. Use `has?` where you'd
use `contains?`.

```compare clojure
(contains? #{1 2} 1)
---
(has? #{1 2} 1)
```

A keyword looks itself up only in a map, a .NET dictionary or `nil`. Calling it with anything else throws an error,
where Clojure returns `nil`.

```lisp
(:name #{:name})
;error> :name: expected a map
```

## Reader syntax

A backquote template takes Clojure's `~x` and `~@xs`, and `,x` and `,@xs` mean the same.

```compare clojure
`(+ 1 ~n ~@more)
---
`(+ 1 ~n ~@more)
```

`x#` makes a fresh name, as in Clojure. A template doesn't qualify symbols with a namespace, but a plain name in it
still means what it meant where the macro was written. See [Templates](templates.md#names-in-templates).

`[1 2]`, `\a` and `@a` read as they do in Clojure. `#\a` also writes a character, and it's how Lispish prints one.

`nil` and `false` are the only false values, and `nil` isn't the empty list, as in Clojure. `nil` is .NET's `null`. See
[True, false, nil and equality](truth.md).
