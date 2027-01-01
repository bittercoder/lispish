# Sets of values and enums

A paint function that only knows red and green shouldn't accept any other keyword. A misspelled `:gren` should be an
error. Use `one-of` to list the values that a parameter accepts. The error shows the list, and what you passed.

```lisp
(defn paint [(colour :type (one-of :red :green))]
  (str "painting it " colour))

(paint :green)
;=> "painting it :green"
(paint :gren)
;error> colour must be one of :red or :green, but was given :gren
```

The listed values can be keywords, strings, numbers, characters, booleans or `nil`. To explain a value, write it with a
description, as in `(:dark "for night")`. The error shows the description.

Use `suggest` instead of `one-of` to offer values without requiring them. `(suggest :csv :tsv)` offers those two in your
editor, and accepts any other value too.

## Named enums

If you use the same list in several places, give it a name with `defenum`. This creates a .NET enum, so C# code sees an
ordinary enum type.

```lisp
(defenum Restart
  "What to do when a child ends."
  (:one-for-one "restarts the child that ended")
  (:one-for-all "restarts them all"))

(defn restart [(how :type Restart)] how)

(restart :one-for-all)
;=> :one-for-all
(type-of (restart :one-for-all))
;=> Restart

(case (restart :one-for-all)
  :one-for-one "one"
  :one-for-all "all")
;=> "all"
```

In C#, the member `:one-for-all` is called `OneForAll`. Capital letters and hyphens don't matter when you write the
keyword, so `:OneForAll` works too. Lispish prints and suggests the spelling that you used in `defenum`.

When you pass a keyword where a `Restart` is expected, it's converted to the enum value. `=`, `case` and `match` treat the
keyword and the enum value as equal, as in the example above.

A keyword that isn't one of the members is an error. The conversion happens for a parameter, `def` or record field
whose type is the enum. Items inside a `(List Restart)` are checked but stay keywords.

After conversion, the value is an enum value, not a keyword. That means `(equals (restart :one-for-all) :one-for-all)` returns `false`. You
can still use it to look up the keyword key in a dictionary or set:

```lisp
(defenum Size :small :large)
(defrecord drink [(size :type Size)])

(def prices {:small 3 :large 4})
(get prices (:size (drink :LARGE)))
;=> 4
```

## .NET enums

An enum from .NET works the same way. Lispish prints and suggests the .NET names, such as `:Monday`, and also accepts
`:monday`. For an enum marked `[Flags]`, you can write a set of keywords as one value.

```lisp
(defn day [(d :type System.DayOfWeek)] d)

(day :monday)
;=> :Monday
(= System.AttributeTargets:Class #{:Class})
;=> true
```

## Listing the values

`values-of` returns each value with its description. A value without one has `nil`.

```lisp
(values-of (one-of :light (:dark "for night")))
;=> ([:light nil] [:dark "for night"])
```

Your editor suggests the values when you type the argument. In the [Playground](playground.md), type `:` or press
Ctrl+Space to list them.
