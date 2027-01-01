# Lispish for Clojure developers

Most Clojure functions read in Lispish as they are. `def`, `defn`, `fn`, `let`, `#(...)`, vector, map and set literals,
keyword lookup, `->`, destructuring, `loop` and `recur`, `for`, atoms, agents, `dosync` and backquote templates with `~`
and `~@` all work. The differences are mostly in what's missing.

```lisp
(defn total [(order :type {:lines (Vector {:price Integer :quantity Integer})})]
  (->> (:lines order)
       (map (fn [line] (* (:price line) (:quantity line))))
       (reduce +)))

(total {:lines [{:price 3 :quantity 2} {:price 5 :quantity 1}]})
;=> 11
```

`:type` declares what `order` holds: a map whose `:lines` is a vector of maps with a `:price` and a `:quantity`.
Declaring it lets Lispish check the code before it runs.

More pages cover [types](clojure-types.md), [collections](clojure-data.md), where most surprises are, and
[.NET, state and concurrency](clojure-dotnet.md). If you use refs, note that Lispish
[calls them trefs](clojure-dotnet.md#state).

## Definitions

A function has one list of parameters, `fn` takes no name and `def` takes no docstring. There's no `letfn`, `declare`
or `defn-`. A function can call one that's defined further down the file.

[Destructuring](destructuring.md) works as in Clojure, without `:syms` and without namespaced keys.

## Loops

`loop`, `recur`, `for` and `doseq` work as [in Clojure](recursion.md). A call in tail position takes no stack either, so
[two functions can call each other](recursion.md#tail-calls) with no `trampoline`. A `recur` that isn't in tail position
isn't an error, and uses stack like any call.

## Records and dispatch

A record's constructor has the record's own name, and each field gets a function to read it. A record isn't a map, so
`(:title b)` doesn't work on it.

```compare clojure
(defrecord Book [title])
(:title (->Book "Dune"))
---
(defrecord book [title])
(:title (book "Dune"))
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
