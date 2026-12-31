# Sets of values and enums

A parameter that takes only a few values can list them. A wrong one fails as the function is called, and the error shows
the list and the nearest value.

```lisp
(defn paint [(colour :type (one-of :red :green))]
  (str "painting it " colour))

(paint :green)
;=> "painting it :green"
(paint :gren)
;error> colour must be one of :red or :green, but was given :gren
```

A value can be a keyword, string, number, character, boolean or `nil`. Write `(value "description")` to say what it
means, which the error shows. `(suggest :csv :tsv)` lists values without refusing others.

## Named enums

`defenum` names a set. It makes a .NET enum, so C# code sees an ordinary enum type.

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

`:one-for-all` is the member `OneForAll`. A keyword names a member whatever the case of its letters and wherever its
hyphens are, so `:OneForAll` works too. A value is printed and completed as `defenum` writes it. A keyword becomes the enum's value where a `Restart` is asked for, and `=`,
`case` and `match` compare the two, as above.

A keyword that names no member is an error there too. A parameter, `def` or record field declared as the enum itself
converts, and the items of a `(List Restart)` stay keywords.

The value that results is the enum's, so `(equals r :one-for-all)` is false. It still looks up the key that `defenum`
writes, in a map or a set:

```lisp
(defenum Size :small :large)
(defrecord drink [(size :type Size)])

(def prices {:small 3 :large 4})
(get prices (:size (drink :LARGE)))
;=> 4
```

## .NET enums

An enum from .NET works the same way. Its values are printed and completed as .NET names them, such as `:Monday`, and
`:monday` is accepted too. One marked `[Flags]` also takes a set of keywords.

```lisp
(defn day [(d :type System.DayOfWeek)] d)

(day :monday)
;=> :Monday
(= System.AttributeTargets:Class #{:Class})
;=> true
```

## Listing the values

`values-of` gives each value with its description, or `nil`.

```lisp
(values-of (one-of :light (:dark "for night")))
;=> ([:light nil] [:dark "for night"])
```

In an editor, the values are offered where you write the argument. In the Playground, type `:` or press Ctrl+Space to
list them.
