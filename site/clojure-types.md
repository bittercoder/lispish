# Types for Clojure developers

Lispish has optional types that you write in a function's signature, and they're checked at each call. The nearest
thing in Clojure is a spec or a Malli schema on a function, with instrumentation always on.

## Signatures

Write `(name :type T)` for a parameter and `:returns T` for the result. [Shapes](shapes.md) type the keys of a map,
much as `s/keys` or a Malli `:map` does.

```compare clojure
(require '[clojure.spec.alpha :as s])
(s/def ::name string?)
(defn greet [{:keys [::name]}]
  (str "Hello " name))
(s/fdef greet
  :args (s/cat :person (s/keys :req [::name]))
  :ret string?)
---
(deftype Person {:name String})

(defn greet [(p :type Person)] :returns String
  (str "Hello " (:name p)))

(greet {:name "Ada"})
;=> "Hello Ada"
(greet {:name 42})
;error> key :name of p to be
```

## How it differs

A spec `fdef` is checked once you instrument the function, and instrumentation checks `:args` only. Lispish checks
declared parameters and the result at every call, with nothing to turn on.

A Clojure type hint such as `^String` helps the compiler avoid reflection. A Lispish type is a check on the value.

`lispish check` and your editor also report wrong values without running the program, as clj-kondo can with the
configuration that Malli generates. Running a program doesn't check the whole of it first. [Strict mode](strict-mode.md) also reports values
whose type can't be told, and you turn it on with `(language :types :strict)` at the top of a file.

## What you can say

A predicate becomes a [`where` type](type-names.md#bounds-and-tests) or a named
[constraint](constraints.md). `(or ...)` and `(and ...)` are [choices](choices.md) and
[intersections](shapes.md#both-of-two-types). A [union](unions.md) is a type with a fixed set of cases, and a `match`
has to cover them all.

```lisp
(defn half [(n :type (where Integer even? "an even number"))]
  (/ n 2))

(half 10)
;=> 5
(half 3)
;error> n must be
```

To check data that arrives from outside, use `matches?`, `explain` and `expect`, which are like `s/valid?`,
`s/explain-data` and `s/assert`. See [checking values](checking-values.md).

[Types and type safety](types.md) covers the rest of the type system.
