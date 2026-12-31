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
;=> :pure
```

| Effect | The function |
| --- | --- |
| `:pure` | only works out a result from its arguments |
| `:reads` | also reads something that can change, such as an atom |
| `:effects` | writes, sends or changes something |
| `:unknown` | calls something that Lispish can't tell about |

A function has the effect of what it calls. `:unknown` covers most .NET calls, macros of your own, and a function that
calls a function that is only known when it runs. [`declare-dotnet`](dotnet-effects.md) says what .NET calls do. A pure function can still throw, or never end.

`effect-of` doesn't run the function. Its `:because` names the calls:

```lisp
(defn shout [x] (println x))
(defn report [x] (shout x))
(:because (effect-of report))
;=> ((report calls shout) (shout calls println))
```

## Functions that take a function

A function that calls what it is given has that function's effect as well. `:of` names the parameters.

```lisp
(defn each-squared [f xs] (map f (map (fn [x] (* x x)) xs)))
(:of (effect-of each-squared))
;=> (f)

(defn show-squares [xs] (each-squared println xs))
(:effect (effect-of show-squares))
;=> :effects
```

This works for `map`, `filter`, `remove`, `mapcat`, `reduce`, `some`, `every?`, `any?` and `take-while`, and for functions
of your own that call a required parameter. Other functions that take a function, such as `sort-by` and `apply`, are
unknown.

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
