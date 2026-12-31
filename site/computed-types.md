# Computed types

A computed type is worked out from a shape or a record you already have. An update to an order, say, takes some of the
order's keys, and you don't have to write them out again.

```lisp
(deftype Order {:id Int32 :total Decimal :note String})

(defn update-order [(changes :type (Partial (Omit Order :id)))]
  (count (keys changes)))

(update-order {:note "gift"})
;=> 1
(update-order {:id 7})
;error> changes has no key :id
```

Editors and `(signature f)` show the result, here `{:total (Optional Decimal) :note (Optional String)}`. Hover over the
type to see what you wrote and what it gives. Completion offers the keys as you write them.

## From a shape

| Written | Gives |
| --- | --- |
| `(Pick S :a :b)` | The keys listed |
| `(Omit S :a)` | The other keys |
| `(Merge S U)` | The keys of both. Where both have a key, `U` wins |
| `(Partial S)` | Every key optional |
| `(Get S :a)` | The type at one key, or `nil` too where the key is optional |
| `(KeysOf S)` | One of the keys, as `(one-of :a :b)` |

`S` is a [shape](shapes.md), a name that `deftype` gave one, or a record, whose fields are its keys. The result is a
shape, so a record doesn't fit it. A key that the shape lacks is an error.

```lisp
(defrecord book [(title :type String) (pages :type Int32)])

(defn sort-by-field [(field :type (KeysOf book))]
  field)

(sort-by-field :pages)
;=> :pages
(sort-by-field :page)
;error> field must be one of :title or :pages
```

## Results that depend on an argument

`match-arg` says what a function returns for each value of one of its parameters. It is written after `:returns`, with
the parameter's name and then each value and its type.

```lisp
(defn totals [(as :type (one-of :list :map))]
  :returns (match-arg as
             :list (List Int32)
             :map (Map Keyword Int32))
  (if (= as :list) (list 3) {:tea 3}))

(totals :map)
;=> {:tea 3}
```

Where the argument is written out, as `:map` is, the result has that type. Where it is only known as the program runs, it
is any of them: `(or (List Int32) (Map Keyword Int32))`. An error says which case applied:

```lisp
(defn totals [(as :type (one-of :list :map))]
  :returns (match-arg as :list (List Int32) :map (Map Keyword Int32))
  (if (= as :list) (list 3) {:tea 3}))

(defn sum [(numbers :type (List Int32))]
  (reduce + 0 numbers))

(sum (totals :map))
;error> numbers must be (List Int32)
```

A `one-of` parameter needs a case for each of its values.

## Choosing by type

`match-type` gives the result of the first pattern that a type fits. The names in square brackets stand for what a
pattern fills, and the last case is `_`, so there is always an answer. It is usually named with
[`deftype` and a type variable](type-variables.md).

```lisp
(deftype Element<T> (match-type T [E] (List E) E _ T))

(defn only [(value :type (Element (List Int32)))]
  value)

(only 3)
;=> 3
(only "three")
;error> value must be Int32, but was given "three", a String
```

Hints show the answer, here `Int32`. Over `(or A B)`, each type is matched by itself and the results are joined. While
`T` is not known, as the program runs, a value is not checked. A `match-type` can't refer to itself.
