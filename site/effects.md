# Effects

Some functions only compute a result. Others print, write to a file or change shared data. The difference matters when
code might run twice, or when your editor wants to run a function while you type. A function's *effect* is what it does
besides returning a result. Lispish works it out, so you don't declare anything:

```lisp
(defn total [(prices :type (List Integer))] (reduce + 0 prices))
(defn double [(x :type Number)] (* 2 x))
(defn shout [x] (println x))

(:effect (effect-of double))
;=> :pure
(:effect (effect-of shout))
;=> :effects
(:effect (effect-of total))
;=> :pure
```

`effect-of` returns one of four effects:

| Effect | The function |
| --- | --- |
| `:pure` | only computes a result from its arguments |
| `:reads` | also reads something that can change, such as an atom |
| `:effects` | writes, sends or changes something |
| `:unknown` | calls something whose effect Lispish doesn't know |

A function has the effects of the functions it calls. The effect is `:unknown` for most .NET calls and your own macros.
It's also `:unknown` if a function calls one that's only known when the program runs. Use
[`declare-dotnet`](dotnet-effects.md) to say what a .NET call does.

A pure function can still throw an exception, or run forever.

`effect-of` doesn't run the function. To find out why a function has an effect, look at `:because`:

```lisp
(defn shout [x] (println x))
(defn report [x] (shout x))
(:because (effect-of report))
;=> ((report calls shout) (shout calls println))
```

## Functions that take a function

A function that calls one of its arguments also has that argument's effect. `:of` lists those parameters:

```lisp
(defn each-squared [(f :type Function) (xs :type (List Integer))] (map f (map (fn [x] (* x x)) xs)))
(:of (effect-of each-squared))
;=> (f)

(defn show-squares [(xs :type (List Integer))] (each-squared println xs))
(:effect (effect-of show-squares))
;=> :effects
```

This works for `map`, `filter`, `remove`, `mapcat`, `reduce`, `some`, `every?`, `any?` and `take-while`. It also works
for your own functions that call a required parameter. Other functions that take a function, such as `sort-by` and
`apply`, have an unknown effect.

## Saying a function is pure

If a function has to stay pure, write `(declare pure)` at the start of its body. It's then an error for the function to
have any other effect.

```lisp
(defn area [(w :type Number) (h :type Number)]
  (declare pure)
  (* w h))
```

```lisp
(defn area [(w :type Number) (h :type Number)]
  (declare pure)
  (println "area")
  (* w h))
;error> area: declared pure, but calls println
```

If a function calls another that's defined later in the file, your editor can still check it, because it reads the
whole file.

## In a transaction

A [transaction](transactions.md) (`dosync`) can be retried, so its body may run more than once. Your editor warns you
about calls inside it that shouldn't be repeated, such as `println` or `swap!` on an atom. Move them into
[`after-commit`](transactions.md) so that they run once. There's no warning for a call whose effect is unknown.

## Checks your editor runs

Your editor can check a value against your own [constraint](constraints.md) while you type. It does this only if the
constraint's `:check` is pure, and the value is written directly in the code. It stops a check that takes too long. In
that case, you see the error when the program runs.
