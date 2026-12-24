# Making a frame

You can make a [frame](data-frames.md) from columns, from rows, or from records and objects you already have. To make one
from a CSV file or other text, see [reading and writing](frames-files.md).

```lisp
(require lispish.frames :as f)

(f/columns :fruit #("apple" "pear") :price #(0.50M 0.75M))
```

`f/columns` takes each column's name, then its values. A name is a keyword or a string, such as `"Unit Price"`. The
values can be any sequence, and every column needs the same number of them.

```lisp
(require lispish.frames :as f)
(f/columns :fruit #("apple" "pear") :price #(0.50M))
;error> f/columns: column :price needs 2 values, one per row like :fruit, but it has 1
```

## From rows

`f/rows` takes the column names, then the rows. Each row has one value for each name, in the same order.

```lisp
(require lispish.frames :as f)

(f/rows #(:fruit :price)
        #(#("apple" 0.50M)
          #("pear" 0.75M)))
```

## From records, maps and objects

`f/from` makes a row from each item of a sequence. With [records](records.md), the fields become the columns, in the
order they're declared.

```lisp
(require lispish.frames :as f)
(defrecord fruit (name price))

(f/from (list (fruit "apple" 0.50M) (fruit "pear" 0.75M)))
```

Maps have no order, so their keys are sorted. A key that a map lacks is missing in that row.

```lisp
(require lispish.frames :as f)
(define stock (f/from #({:fruit "apple" :count 3} {:fruit "pear"})))

(f/column-names stock)
;=> #(:count :fruit)
(f/column stock :count)
;=> #(3 nil)
```

For a .NET object, the columns are its public properties. An object with none, such as a tuple, gives its public fields.
This works on the result of a [LINQ](linq.md) query too.

```lisp
(require lispish.frames :as f)

(f/from (list (new System.Version 1 2) (new System.Version 3 4)))
```

## Column types

A column's type comes from its values.

| Type | Values |
|---|---|
| `:int` | integers that fit in 64 bits |
| `:double` | doubles and floats, with or without integers |
| `:decimal` | decimals, with or without integers |
| `:string` | strings |
| `:bool` | `true` and `false` |
| `:date` | .NET `DateOnly` and `DateTime` values |
| `:any` | anything else, or a mix, such as decimals with doubles |

Integers in a `:double` or `:decimal` column are converted to that type. A column of dates returns `DateOnly` values if
it was made only from those, and `DateTime` values otherwise.

```lisp
(require lispish.frames :as f)

(f/column (f/columns :x #(1 2.5)) :x)
;=> #(1.0 2.5)
```

## Missing values

`nil` marks a missing value, in a column of any type. It doesn't change the column's type. A column of only `nil` is
`:any`.

```lisp
(require lispish.frames :as f)

(define scores (f/columns :score #(90 nil 72)))
(f/column (f/schema scores) :type)
;=> #(:int)
```
