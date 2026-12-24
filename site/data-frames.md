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
[send it to a process](process-sharing.md). For a worked example that ends in a live chart, follow the
[tutorial](frames-tutorial.md).

| To | Read |
|---|---|
| make a frame from values, records or objects | [Making a frame](frames-creating.md) |
| use CSV, JSON, Markdown or HTML | [Reading and writing](frames-files.md) |
| filter, add columns and sort | [Selecting and changing](frames-selecting.md) |
| total and summarise | [Grouping](frames-grouping.md) |
| combine frames | [Joining and reshaping](frames-joining.md) |
| control the table that's drawn | [Showing a frame](frames-showing.md) |
| plot a frame | [Charts](frames-charts.md) |
| collect rows from a channel, process or flow | [Rows as they arrive](frames-channels.md) |
| read only what you use of a file | [Lazy plans](frames-lazy.md) |
| handle a file too big for memory | [Large files](frames-streaming.md) |
| query with SQL, or use Parquet and Arrow | [SQL, Parquet and Arrow](frames-duckdb.md) |
| know why something is fast or slow | [How a frame is stored](frames-storage.md) and [benchmarks](frames-benchmarks.md) |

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
