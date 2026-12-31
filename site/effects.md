# Effects

Lispish works out what a function does besides returning a result. You don't write anything for it.

```lisp
(defn total [prices] (reduce + 0 prices))
(defn double [x] (* 2 x))
(defn shout [x] (println x))

(:effect (effect-of double))
;=> :pure
(:effect (effect-of shout))
;=> :effects
(:effect (effect-of total))
;=> :unknown
```

| Effect | The function |
| --- | --- |
| `:pure` | only works out a result from its arguments |
| `:reads` | also reads something that can change, such as an atom |
| `:effects` | writes, sends or changes something |
| `:unknown` | calls something that Lispish can't tell about |

A function has the effect of what it calls. `:unknown` covers most .NET calls, macros of your own, and a function that
calls one it was given. It also covers `map`, `filter`, `reduce` and the other functions that take a function, which is
why `total` is unknown. A pure function can still throw, or never end.

`effect-of` doesn't run the function. Its `:because` names the calls:

```lisp
(defn report [x] (shout x))
(:because (effect-of report))
;=> ((report calls shout) (shout calls println))
```

## Saying a function is pure

`(declare pure)` at the start of a body makes it an error for the function to be anything else.

```lisp
(defn area [w h]
  (declare pure)
  (* w h))
```

```lisp
(defn area [w h]
  (declare pure)
  (println "area")
  (* w h))
;error> area: declared pure, but calls println
```

A function that is called before it is defined is left to your editor, which reads the whole file.

## In a transaction

A `dosync` that is retried runs again. Your editor warns of a call in one that would be repeated, such as `println`, or a
`swap!` of an atom. Put it in [`after-commit`](transactions.md) to run it once. A call whose effect isn't known gets no warning.

## Checks your editor runs

Your editor runs the `:check` of a [constraint](constraints.md) on a value you write out, but only where the check is
pure. It gives up after a short time, and the program then reports the value when it runs.
