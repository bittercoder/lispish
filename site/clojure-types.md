# Types for Clojure developers

You might use spec or Malli to catch a function being called with the wrong data. In Lispish, you can write optional
types in a function's signature instead, and they're checked at each call. It's like a spec or a Malli schema on a
function, with instrumentation always on.

## Signatures

Write `(name :type T)` for a parameter and `:returns T` for the result. [Shapes](shapes.md) type the keys of a map,
much as `s/keys` or a Malli `:map` does. In the example, `deftype` names a shape. Its one key is `:name`, and the value
of that key has to be a `String`.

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
;error> greet: key :name of p must be String, but is 42, an Integer
```

## How it differs

A spec `fdef` is checked once you instrument the function, and instrumentation checks `:args` only. Lispish checks
declared parameters and the result at every call, with nothing to turn on.

A Clojure type hint such as `^String` helps the compiler avoid reflection. A Lispish type is a check on the value.

`lispish check` and your editor also report wrong values without running the program, as clj-kondo can with the
configuration that Malli generates. Running a program doesn't check the whole of it first.

[Strict mode](strict-mode.md) is on by default, so these tools also report values whose type can't be worked out. To
turn it off for a file, write `(language :types :loose)` at the top.

## Other kinds of type

Where you'd use a predicate in a spec, use a [`where` type](type-names.md#constraints-and-tests) or define a named
[constraint](constraints.md). To accept either of two types, use a [choice](choices.md), written `(or A B)`. To require both, such as the keys of two
map shapes, use [`(and A B)`](shapes.md#both-of-two-types).

`(where Integer even? "an even number")` has three parts. They are a type, a function that tests the value, and a
description for the error message.

A [union](unions.md) is a type with a fixed set of cases. A `match` on a union has to cover them all.

```lisp
(defn half [(n :type (where Integer even? "an even number"))]
  (/ n 2))

(half 10)
;=> 5
(half 3)
;error> half: n must be an even number, but was given 3, an Integer
```

To check data that arrives from outside, use `matches?`, `explain` and `expect`, which are like `s/valid?`,
`s/explain-data` and `s/assert`. Each takes the type first and the value second. See
[checking values](checking-values.md).

```lisp
(deftype Person {:name String})

(matches? Person {:name "Ada"})
;=> true
(map :expected (explain Person {:name 42}))
;=> (String)
```

`explain` returns one dictionary for each problem, and `:expected` is the type that was wanted there. `expect` returns
the value, or throws if it doesn't fit.

[Types and type safety](types.md) covers the rest of the type system.
