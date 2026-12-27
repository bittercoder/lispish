# Lispish for Clojure developers

Most Clojure functions read in Lispish as they are. `def`, `defn`, `fn`, `let`, `#(...)`, vector, map and set literals,
keyword lookup, `->`, atoms and backquote templates with `~` and `~@` all work. The differences are mostly in what's
missing.

```lisp
(defn total [order]
  (->> (:lines order)
       (map #(* (:price %) (:quantity %)))
       (reduce +)))

(total {:lines [{:price 3 :quantity 2} {:price 5 :quantity 1}]})
;=> 11
```

Two more pages cover [collections](clojure-data.md), where most surprises are, and
[.NET and concurrency](clojure-dotnet.md).

## Definitions

Parameter lists and `let` don't destructure. A function has one list of parameters, `fn` takes no name and `def` takes
no docstring. Use [`match`](pattern-matching.md) to take a value apart.

```lisp
(defn greet [person]
  (match person
    (list name age) (str name " is " age)))

(greet (list "Ann" 36))
;=> "Ann is 36"
```

There's no `letfn`, `declare` or `defn-`. A function can call one that's defined further down the file.

## Loops

There's no `loop`, `recur` or `for`. A call in tail position takes no stack, so you write a loop as a function. This
includes [two functions that call each other](recursion.md).

```lisp
(defn count-down [n]
  (if (= n 0)
      :done
      (count-down (- n 1))))

(count-down 100000)
;=> :done
```

`doseq` takes one name and one sequence.

## Records and dispatch

A record's constructor has the record's own name, and each field gets a function to read it. A record isn't a map, so
`(:title b)` doesn't work on it.

```compare clojure
(defrecord Book [title])
(:title (->Book "Dune"))
---
(defrecord book [title])
(book-title (book "Dune"))
;=> "Dune"
```

`defprotocol`, `extend` and `satisfies?` are [there](protocols.md). Instead of `defmulti`, use
[`defgeneric`](generics.md), which chooses a method by the types of the arguments. It can't dispatch on the result of a
function.

[Unions](unions.md) are new to you: a type with a fixed set of cases, taken apart with `match`.

## Modules and macros

There's no `ns`. A file that starts with `(module name (export ...))` is a [module](modules.md), and only what it
exports is visible outside it. `require` takes `:as` and `:refer`.

```compare clojure
(ns acme.app
  (:require [acme.strings :as s]))
(s/shout "hi")
---
(require acme.strings :as s)
(s/shout "hi")
```

[Templates](templates.md) have `x#` for fresh names. They don't add a namespace to symbols. Of the threading macros,
only `->` and `->>` are built in.

The reader has no `#_`, no `#"..."` regular expressions and no `^` metadata. There's no `comment` form either. Start a
comment with `;`, or wrap it in `#|` and `|#`.
