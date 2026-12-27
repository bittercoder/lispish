# Lispish for Clojure developers

Lispish writes code much as Clojure does, but it isn't Clojure. This page compares the syntax. Three more pages
cover [data](clojure-data.md), [abstractions](clojure-abstractions.md) and [.NET and concurrency](clojure-dotnet.md).

```compare clojure
(let [x 1
      y 2]
  (+ x y))
---
(let [x 1
      y 2]
  (+ x y))
```

## Vectors and functions

Forms have Clojure's shapes, with parameters and bindings in square brackets. A vector is written `[1 2 3]`. The items
of vector, map and set literals are evaluated.

`#(...)` is a [short function](lambdas.md#short-functions), with `%`, `%2` and `%&` as in Clojure. You can also write
`%.Length` to read a .NET member of an argument.

```compare clojure
[1 2 3]
---
[1 2 3]
===
(map #(* % 2) [1 2])
---
(map #(* % 2) [1 2])
```

```lisp
(map #(* 2 %.Length) ["tea" "cake"]) ;=> (6 8)
```

## Definitions

`def`, `defn` and `fn` are written as in Clojure. A function can't have more than one list of parameters, and `fn`
takes no name. `def` takes no docstring, and there's no `defn-`: a [module](modules.md) exports what others can use.

```lisp
(def pi 3.14)
(defn area "The area of a circle." [r] (* pi r r))
(area 2) ;=> 12.56
(map (fn [x] (* x 2)) (list 1 2)) ;=> (2 4)
```

`let` and parameter lists don't destructure, and there's no `letfn`. Use [`match`](pattern-matching.md) to take a value apart.

## Loops

There's no `loop`, `recur` or `for`. `doseq` takes one name and one sequence. A function that calls itself in tail position takes no stack, so you write a loop as a
function. So do two functions that call each other. [Loops and recursion](recursion.md) says which calls are in tail
position.

```lisp
(defn count-down [n]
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

A backquote template takes Clojure's `~x` and `~@xs`, and a comma is whitespace.

```compare clojure
`(+ 1 ~n ~@more)
---
`(+ 1 ~n ~@more)
```

`x#` makes a fresh name, as in Clojure. A template doesn't qualify symbols with a namespace, but a plain name in it
still means what it meant where the macro was written. See [Templates](templates.md#names-in-templates).

`[1 2]`, `\a`, `@a` and `#(...)` read as they do in Clojure. There's no `#_`, no `#"..."` regular expression and
no `^` metadata.

`nil` and `false` are the only false values, and `nil` isn't the empty list, as in Clojure. `nil` is .NET's `null`. See
[True, false, nil and equality](truth.md).
