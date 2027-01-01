# Computed types

Say you have an `Order` type, and a function that updates an order. An update takes some of the same keys, but not the
id. If you write a second type by hand, you have to change it every time `Order` changes. A *computed type* is made from a
type you already have. Here `Omit` removes `:id`, and `Partial` makes every other key optional:

```lisp
(deftype Order {:id Int32 :total Decimal :note String})

(defn update-order [(changes :type (Partial (Omit Order :id)))]
  (count (keys changes)))

(update-order {:note "gift"})
;=> 1
(update-order {:id 7})
;error> the type of changes does not allow the key :id
```

The type of `changes` is `{:total (Optional Decimal) :note (Optional String)}`. Your editor and `(signature f)` show
it in this form. Hover over the type to see what you wrote as well. Your editor suggests the keys as you type.

## From a shape

These computed types start from a shape, written `S` or `U`.

| Written | Result |
| --- | --- |
| `(Pick S :a :b)` | The keys listed |
| `(Omit S :a)` | The other keys |
| `(Merge S U)` | The keys of both. Where both have a key, `U` wins |
| `(Partial S)` | Every key optional |
| `(Get S :a)` | The type at one key, or `nil` too where the key is optional |
| `(KeysOf S)` | A type that accepts one of the key names, like `(one-of :a :b)` |

`S` can be a [shape](shapes.md), the name of one, or a record. A record's fields count as its keys. `Pick`, `Omit`, `Merge` and `Partial` make a shape, so you can't pass a record where their result is expected. Naming a key that `S` doesn't have is an error.

For example, `KeysOf` limits an argument to the names of a record's fields:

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

Some functions return a different type depending on an argument, such as a list or a dictionary. Use `match-arg` after
`:returns` to say which. Write the parameter's name, and then each of its values with the type that's returned:

```lisp
(defn totals [(as :type (one-of :list :map))]
  :returns (match-arg as
             :list (List Int32)
             :map (Map Keyword Int32))
  (if (= as :list) (list 3) {:tea 3}))

(totals :map)
;=> {:tea 3}
```

When you write the argument directly, such as `(totals :map)`, Lispish knows which type is returned. When the argument
is a variable, the result could be either: `(or (List Int32) (Map Keyword Int32))`.

In this example, `(totals :map)` returns a dictionary, so passing it to `sum` is an error:

```lisp
(defn totals [(as :type (one-of :list :map))]
  :returns (match-arg as :list (List Int32) :map (Map Keyword Int32))
  (if (= as :list) (list 3) {:tea 3}))

(defn sum [(numbers :type (List Int32))]
  (reduce + 0 numbers))

(sum (totals :map))
;error> numbers must be (List Int32)
```

If the parameter is a `one-of`, give a case for each of its values.

## Choosing by type

`match-type` chooses a type based on another type. For example, given a list type it can choose the item type, and given any other type it can keep that type. You usually give a `match-type` a name with [`deftype` and a type variable](type-variables.md).

Below, `T` is the type being matched. `[E]` declares a name for the part that a pattern finds. The pattern `(List E)`
matches a list, and the result is its item type `E`. The last case, `_`, matches everything else, and its result is `T`.

```lisp
(deftype Element<T> (match-type T [E] (List E) E _ T))

(defn only [(value :type (Element (List Int32)))]
  value)

(only 3)
;=> 3
(only "three")
;error> value must be Int32, but was given "three", a String
```

So `(Element (List Int32))` is `Int32`, and your editor shows that. If `T` is `(or A B)`, `A` and `B` are matched
separately, and the result is either of the two answers. If `T` isn't known when the program runs, the value isn't
checked. A `match-type` can't refer to itself.
