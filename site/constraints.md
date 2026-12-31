# Constraints

A constraint narrows a type, as `:min` narrows `Integer`. `defconstraint` declares your own, which is written and
reported like a built-in one.

```lisp
(defconstraint multiple-of "The number has to divide by n."
  :on Integer
  [(n :type Integer)]
  :check (fn [value n] (= 0 (mod value n)))
  :error (fn [value n] (str "has to be a multiple of " n)))

(defn pack [(eggs :type (Integer :multiple-of 6 :min 6))]
  (/ eggs 6))

(pack 12)
;=> 2
(pack 8)
;error> eggs has to be a multiple of 6
```

| Part | Says |
| --- | --- |
| The doc | What completion and hover show |
| `:on` | The type it narrows, or several as `[String List]`. Elsewhere it is an error |
| The parameters | What is written after `:multiple-of`, typed like a function's. `[]` for nothing |
| `:check` | A function of the value and then the parameters, which returns `true` or `false` |
| `:error` | What the value has to do, as text. Without it, the error names the type |

What follows the keyword is written out, such as `6` or `"abc"`, and is checked against the parameter's type where it is
written. Several constraints on one type all have to hold.

A module exports a constraint like any other name, and it is written with the module's alias, as in
`(Integer :eggs/multiple-of 6)`.

## Before running

Your editor completes a constraint after the type, shows what it takes, and reports one that does not suit the type.
The built-in bounds are checked as you type. It runs your `:check` too, where that is [pure](effects.md). Otherwise a
value that fails it is reported when the program runs.

## Built-in constraints

| Written | On |
| --- | --- |
| `:min`, `:max` | `Integer`, `Number` |
| `:min-length`, `:max-length` | `String`, `List`, `Vector`, `Set`, `Map`, `Array`, `Seq` |
| `:matches` | `String` |
