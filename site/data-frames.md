# Data frames

A *frame* is a table with named columns, where every column has a type. Use one for data that has the same fields in
every row, such as orders or test results. Frames are in `lispish.frames`, a
[built-in module](loading.md#built-in-modules).

```lisp
(require lispish.frames :as f)

(f/columns :name #("Ada" "Grace" "Alan")
           :born #(1815 1906 1912))
```

The page draws the frame that the example returns. A frame never changes, so you can
[send it to a process](process-sharing.md). [Making a frame](frames-creating.md) shows the other ways to make one. See
[reading and writing](frames-files.md) for CSV and other files, [selecting and changing](frames-selecting.md) for
filtering and sorting, [grouping](frames-grouping.md) for totals, [joining and reshaping](frames-joining.md) to
combine frames, [showing a frame](frames-showing.md) for how it's drawn, and [charts](frames-charts.md) to plot one.
To build a frame from a channel or a flow, see [frames from rows as they arrive](frames-channels.md).
To read only what you use of a large file, write a [lazy plan](frames-lazy.md). For a file too big for memory, see
[Large files](frames-streaming.md).

## Rows

A frame is also a [sequence](sequences.md) of its rows. Each row is a map keyed by the column names as keywords, so
`map`, `filter`, `reduce` and `count` work on it.

```lisp
(require lispish.frames :as f)
(define people (f/columns :name #("Ada" "Grace") :born #(1815 1906)))

(count people)
;=> 2
(map (=> row (get row :name)) people)
;=> ("Ada" "Grace")
(count (filter (=> row (> (get row :born) 1900)) people))
;=> 1
```

These return ordinary sequences and numbers. To keep rows and get a frame back, use
[`f/where`](frames-selecting.md#choosing-rows).

## Taking a frame apart

`f/column` returns a column as a vector. `f/row` returns one row as a map, and `f/cell` returns one value. Rows count
from 0, and a row that isn't there is `nil`.

```lisp
(require lispish.frames :as f)
(define people (f/columns :name #("Ada" "Grace") :born #(1815 1906)))

(f/column people :born)
;=> #(1815 1906)
(get (f/row people 1) :name)
;=> "Grace"
(f/cell people 0 "born")
;=> 1815
(f/cell people 5 :born)
;=> nil
```

You can name a column with a keyword or a string: `:born` and `"born"` are the same column. A name that isn't there is
an error.

```lisp
(require lispish.frames :as f)
(f/column (f/columns :born #(1815)) :age)
;error> f/column: there is no column :age; the columns are :born
```

## Names, size and types

`f/column-names` returns the names in order. `f/shape` returns the number of rows and the number of columns.

```lisp
(require lispish.frames :as f)
(define people (f/columns :name #("Ada" "Grace") :born #(1815 1906)))

(f/column-names people)
;=> #(:name :born)
(f/shape people)
;=> #(2 2)
```

`f/schema` returns a frame with a row for each column, holding its name under `:column` and its type under `:type`.
[Column types](frames-creating.md#column-types) lists the types.

```lisp
(require lispish.frames :as f)

(f/schema (f/columns :name #("Ada") :born #(1815)))
```
