# Matching inside values

A [`match`](pattern-matching.md) pattern can take a value apart and name what's inside. This works for union cases,
records, lists, .NET dictionaries and the properties of any object.

## Unions and records

Write a case of a [union](unions.md), or a [record](records.md), like its constructor, with a pattern for each field.

```lisp
(defrecord point [x y])

(defn where [p]
  (match p
    (point 0 0) :origin
    (point 0 _) :on-the-y-axis
    (point x y) :when (= x y) :diagonal
    :else :elsewhere))

(where (point 3 3))
;=> :diagonal
(where (point 0 5))
;=> :on-the-y-axis
```

A field can hold any pattern, so one clause can look several levels down.

```lisp
(defunion shape (circle radius) (rect width height) (dot))
(defunion wrapper (boxed inner) (nothing))

(defn describe [w]
  (match w
    (boxed (circle r)) :when (> r 10) :big-circle
    (boxed (rect 0 _)) :flat
    (boxed _) :other
    (nothing) :empty))

(describe (boxed (circle 20)))
;=> :big-circle
(describe (boxed (rect 0 5)))
;=> :flat
(describe (boxed (dot)))
;=> :other
```

Clauses that look inside a case count together towards [covering it](pattern-matching.md#covering-every-case).
`(boxed (circle _))`, `(boxed (rect _ _))` and `(boxed (dot))` cover `boxed`, as `(boxed _)` does. A constant, type or
property can't be counted, so only a name covers the field it's in.

## Lists

`(list pattern...)` fits a sequence with that many items, and matches each item with its pattern. `&` takes the rest of
the items, as a sequence.

```lisp
(defn describe [xs]
  (match xs
    (list) :none
    (list x) (str "just " x)
    (list x y) (str x " and " y)
    (list x & more) (str x " and " (count more) " more")))

(describe '())
;=> :none
(describe '(1 2))
;=> "1 and 2"
(describe '(1 2 3 4))
;=> "1 and 3 more"
```

`(cons head tail)` is the same as `(list head & tail)`.

List patterns work on lists, vectors, lazy sequences, arrays and other .NET collections. They don't fit strings,
dictionaries or `nil`.

```lisp
(language :types :loose)   ; strict mode reports the clause that nil can never match
(match nil
  (list) :empty
  :else :not-a-list)
;=> :not-a-list
```

## Dictionaries

`(dict key pattern...)` fits a .NET dictionary, such as a `mutable-dict`, that has every key. It matches each key's
value with the pattern after it, and ignores other keys. A key is evaluated, so it can also be a variable.

```lisp
(def order (mutable-dict ("customer" "Ann") ("lines" (list 1 2 3))))

(match order
  (dict "customer" name "lines" (list first & _)) (str name " starts with " first)
  :else "not an order")
;=> "Ann starts with 1"
```

`dict` doesn't fit a map written `{...}`. Read a map with `get`.

## Properties

`(Type name :Property pattern...)` also matches properties of the value. It works on any .NET object. Write `_` if you
don't need to name the value.

```lisp
(match "abc"
  (string _ :Length 3) :three
  :else :other)
;=> :three

(match (new System.Text.StringBuilder "hello")
  (System.Text.StringBuilder sb :Length n) :when (> n 3) (str "long: " n)
  :else "short")
;=> "long: 5"
```
